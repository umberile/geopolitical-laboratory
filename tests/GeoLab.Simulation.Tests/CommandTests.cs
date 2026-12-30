using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Tests;

/// <summary>Headquarters below national command, allies who fight together, and borrowed depots.</summary>
public class CommandTests
{
    /// <summary>
    /// Two duels side by side, joined at the back. Red's northern and southern armies each have a
    /// headquarters, and only the northern one wants to attack.
    /// </summary>
    private static ScenarioFile TwoFronts()
    {
        var duel = TestWorlds.Duel();
        var south = duel.Regions.Select(r => r with { Id = "s-" + r.Id, Name = "s-" + r.Id, Center = [r.Center[0], 900], Polygon = [.. r.Polygon.Select((v, i) => i % 2 == 1 ? v + 600 : v)] });
        var southRoads = duel.Connections.Select(c => c with { A = "s-" + c.A, B = "s-" + c.B });
        return duel with
        {
            Id = "two-fronts",
            Regions = [.. duel.Regions, .. south],
            Connections = [.. duel.Connections, .. southRoads, new() { A = "red-home", B = "s-red-home", LengthKm = 60, Capacity = 12_000 }],
            Headquarters =
            [
                new() { Id = "north", Name = "Northern Army", ShortName = "N", Country = "red", Sector = ["red-front"], Objectives = [new() { Region = "blue-home", Priority = 9000 }], Aggression = 9000, AttackThreshold = 11_000 },
                new() { Id = "south", Name = "Southern Army", ShortName = "S", Country = "red", Sector = ["s-red-front"], Aggression = 0, AttackThreshold = 100_000 },
            ],
            Formations =
            [
                .. duel.Formations.Select(f => f with { Headquarters = f.Country == "red" ? "north" : null }),
                .. duel.Formations.Select(f => f with { Id = "s-" + f.Id, Region = "s-" + f.Region, Headquarters = f.Country == "red" ? "south" : null }),
            ],
        };
    }

    [Fact]
    public void EachHeadquartersFollowsItsOwnCommander()
    {
        var sim = new Simulator(TwoFronts(), 1);
        for (int i = 0; i < 24 * 20; i++) sim.Step();
        var w = sim.World;
        var attacks = w.Events.All.Where(e => e.Kind == EventKind.AttackOrdered && e.Countries[0] == 0).ToList();
        Assert.NotEmpty(attacks);
        Assert.StartsWith("Northern Army orders an attack on blue-front", attacks[0].Headline);
        Assert.All(attacks, e => Assert.Single(e.Formations.Select(f => w.Formations[f].Command).Distinct()));
        Assert.Equal(0, w.Regions[2].Controller); // The bold one took blue-front.
        Assert.Equal(1, w.Regions[6].Controller); // The cautious one left s-blue-front alone.
    }

    [Fact]
    public void ACommanderCanBeChangedAndFollowsANewNationalLeadership()
    {
        var sim = new Simulator(TwoFronts(), 1);
        var south = sim.World.Commands[1];
        sim.Intervene(new Intervention(0, "headquarters", "south", "attackThreshold", 11_000));
        sim.Intervene(new Intervention(0, "headquarters", "south", "aggression", 9000));
        Assert.Equal((9000, 11_000), (south.Aggression, south.AttackThreshold));
        Assert.Contains("Southern Army", sim.World.Events.All[^1].Headline);
        for (int i = 0; i < 24 * 20; i++) sim.Step();
        Assert.Contains(sim.World.Events.All, e => e.Headline.StartsWith("Southern Army orders an attack on ", StringComparison.Ordinal));

        sim = new Simulator(TwoFronts(), 1);
        var north = sim.World.Commands[0];
        sim.Intervene(new Intervention(0, "country", "red", "attackThreshold", 20_000));
        Assert.Equal(19_000, north.AttackThreshold); // Still a little bolder than the nation, as before.
        Assert.NotNull(Interventions.Problem(sim.World, new Intervention(0, "headquarters", "nobody", "aggression", 1)));
    }

    [Fact]
    public void NationalCommandFillsGapsNoHeadquartersCovers()
    {
        var s = TwoFronts();
        // Nothing holds the southern front, and the only headquarters is far to the north.
        s = s with { Headquarters = [s.Headquarters[0] with { AttackThreshold = 100_000 }], Formations = [.. s.Formations.Where(f => !(f.Id.StartsWith("s-", StringComparison.Ordinal) && f.Country == "red"))] };
        s = s with { Rules = s.Rules with { CommandReach = 0 } };
        var sim = new Simulator(s, 1);
        for (int i = 0; i < 24 * 8; i++) sim.Step();
        // The southern depot is outside the headquarters' concern, but a nation would not leave it empty.
        Assert.Contains(sim.World.Formations, f => f.Country == 0 && (f.Location is 4 or 5) && f.Order.Reason.Contains("nothing was holding", StringComparison.Ordinal));
    }

    [Fact]
    public void ArmiesWithoutACommonSuperiorFightLessWellTogether()
    {
        ScenarioFile With(string? firstSuperior, string? secondSuperior)
        {
            var s = TwoFronts();
            return s with
            {
                Headquarters = [new() { Id = "top", Name = "Top", ShortName = "T", Country = "red" }, s.Headquarters[0] with { Superior = firstSuperior }, s.Headquarters[1] with { Superior = secondSuperior }],
            };
        }
        int Together(ScenarioFile s)
        {
            var w = new Simulator(s, 1).World;
            return CombatModel.Coordination(w, w.Formations.Where(f => f.Country == 0));
        }
        int penalty = new RulesDef().DividedCommandPenalty;
        Assert.Equal(Fx.One, Together(With("top", "top")));
        Assert.Equal(Fx.One - penalty, Together(With("top", null)));
        Assert.Equal(Fx.One - penalty, Together(With(null, null)));
        Assert.Equal(Fx.One, Together(TestWorlds.Duel()));
    }

    // ---- Alliances --------------------------------------------------------------------------

    /// <summary>The duel at peace, with green allied to blue and black allied to red.</summary>
    private static ScenarioFile Blocs(bool bound, params WarDef[] wars)
    {
        var duel = TestWorlds.Duel(war: false);
        CountryDef Copy(string id) => duel.Countries[1] with { Id = id, Name = id, Code = id };
        return duel with
        {
            Countries = [.. duel.Countries, Copy("green"), Copy("black")],
            Alliances = [new() { Name = "West", Members = ["blue", "green"], MutualDefense = bound }, new() { Name = "East", Members = ["red", "black"], MutualDefense = bound }],
            Wars = [.. wars],
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MutualDefenseBringsAlliesIn(bool bound)
    {
        var declared = new Simulator(Blocs(bound), 1);
        declared.Intervene(new Intervention(0, "relation", "red/blue", "war", 1));
        var scripted = new Simulator(Blocs(bound, new WarDef { Attacker = "red", Defender = "blue" }), 1);
        foreach (var w in new[] { declared.World, scripted.World })
        {
            Assert.True(w.Hostile(0, 1));
            Assert.Equal(bound, w.Hostile(0, 2));
            Assert.Equal(bound, w.Hostile(3, 1));
            Assert.Equal(bound, w.Hostile(3, 2));
            Assert.False(w.Hostile(1, 2));
        }
        Assert.Equal(bound ? 4 : 2, declared.World.Events.All[^1].Countries.Count);
        Assert.Equal(bound, declared.World.Events.All[^1].Causes.Any(c => c.Factor == "Mutual defence"));

        declared.Intervene(new Intervention(0, "relation", "red/blue", "war", 0));
        Assert.False(declared.World.IsAtWar(0) || declared.World.IsAtWar(1) || declared.World.IsAtWar(2) || declared.World.IsAtWar(3));
    }

    /// <summary>Green has no claims of its own, so only its ally's lost region can be its goal.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACountryFightsForAnAlliesLostLand(bool committed)
    {
        var s = Blocs(true, new WarDef { Attacker = "red", Defender = "blue" });
        s = s with
        {
            Countries = [.. s.Countries.Select(c => c.Id == "green" ? c with { Objectives = [], AllianceCommitment = committed ? 9000 : 0 } : c)],
            Regions = [.. s.Regions.Select(r => r.Id == "blue-front" ? r with { Controller = "red" } : r)],
            Formations = [.. s.Formations.Where(f => f.Country == "red"), .. s.Formations.Where(f => f.Country == "blue").Select(f => f with { Country = "green", Region = "blue-home" })],
        };
        var w = new Simulator(s, 1);
        w.Run(48);
        Assert.Equal(committed ? 2 : -1, w.World.Countries[2].Objective);
        if (committed) Assert.Contains("belongs to an ally, blue", w.World.Events.All.SelectMany(e => e.Causes).Select(c => c.Detail).Aggregate("", (a, b) => a + b));
    }

    [Fact]
    public void AForceAbroadLivesOnASharedDepotAndItsOwnStocks()
    {
        ScenarioFile Guests(bool shared)
        {
            var s = Blocs(true);
            var guest = TestWorlds.Duel().Formations[0] with { Id = "g", Country = "green", Region = "blue-home", Supply = 2000 };
            return s with
            {
                Countries = [.. s.Countries.Select(c => c.Id == "green" ? c with { SupplyPerDay = new() } : c)],
                Regions = [.. s.Regions.Select(r => r.Id == "blue-home" && shared ? r with { DepotSharedWith = ["green"] } : r)],
                Formations = [.. s.Formations, guest],
            };
        }
        (long Used, int Days) Run(bool shared)
        {
            var sim = new Simulator(Guests(shared), 1);
            long before = sim.World.Countries[2].Supplies[TestWorlds.Fuel];
            for (int i = 0; i < 24 * 5; i++) sim.Step();
            return (before - sim.World.Countries[2].Supplies[TestWorlds.Fuel], sim.World.Formations[^1].SupplyDays(TestWorlds.Fuel));
        }
        var with = Run(true);
        var without = Run(false);
        Assert.True(with.Used > 0 && with.Days > without.Days, $"{with} and {without}");
        Assert.Equal(0, without.Used);
    }

    [Fact]
    public void BadHeadquartersAreReported()
    {
        var s = TwoFronts();
        string All(ScenarioFile f) => string.Join('\n', ScenarioLoader.Validate(f));
        Assert.Equal("", All(s));
        Assert.Contains("under its own command", All(s with { Headquarters = [s.Headquarters[0] with { Superior = "south" }, s.Headquarters[1] with { Superior = "north" }] }));
        Assert.Contains("unknown superior 'x'", All(s with { Headquarters = [s.Headquarters[0] with { Superior = "x" }, s.Headquarters[1]] }));
        Assert.Contains("not a headquarters of its country", All(s with { Formations = [.. s.Formations.Select(f => f with { Headquarters = "north" })] }));
        Assert.Contains("covers unknown region 'x'", All(s with { Headquarters = [s.Headquarters[0] with { Sector = ["x"] }, s.Headquarters[1]] }));
        Assert.Contains("not an ally", All(s with { Regions = [.. s.Regions.Select(r => r with { DepotSharedWith = [r.Owner == "red" ? "blue" : "red"] })] }));
    }
}
