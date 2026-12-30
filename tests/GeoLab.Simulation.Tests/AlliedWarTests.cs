using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Tests;

/// <summary>Several countries on a side, encircled pockets, and what a command may not neglect.</summary>
public class AlliedWarTests
{
    private const int Red = 0, Blue = 1, Green = 2, BlueFront = 2;

    /// <summary>The duel, with green allied to blue and black allied to red.</summary>
    private static ScenarioFile Blocs(bool bound = true, bool war = true)
    {
        var duel = TestWorlds.Duel(war: war);
        CountryDef Copy(string id) => duel.Countries[1] with { Id = id, Name = id, Code = id };
        return duel with
        {
            Countries = [.. duel.Countries, Copy("green"), Copy("black")],
            Alliances = [new() { Name = "West", Members = ["blue", "green"], MutualDefense = bound }, new() { Name = "East", Members = ["red", "black"], MutualDefense = bound }],
        };
    }

    private static ScenarioFile Change(ScenarioFile s, string region, Func<RegionDef, RegionDef> change) =>
        s with { Regions = [.. s.Regions.Select(r => r.Id == region ? change(r) : r)] };

    [Fact]
    public void WarsAndTheirAnnouncementsNameEveryoneDrawnIn()
    {
        var first = new Simulator(Blocs(), 1).World.Events.All[0];
        Assert.Equal([0, 1, 2, 3], first.Countries.Order());
        Assert.Contains(first.Causes, c => c.Factor == "Mutual defence" && c.Detail.Contains("green, black"));
    }

    [Fact]
    public void OnlyAlliesInTheSameWarCountAsHelp()
    {
        var s = Blocs(bound: false);
        // Green's division stands at the front, but green is not at war.
        s = s with
        {
            Formations = [.. s.Formations.Where(f => f.Country == "red"), .. new[] { "b1", "b2", "b3" }.Select(id => s.Formations[3] with { Id = id, Region = "blue-home" }), s.Formations[3] with { Id = "g", Country = "green" }],
        };
        var sim = new Simulator(s, 1);
        Assert.False(sim.World.FightsBeside(Blue, Green));
        sim.Run(24);
        Assert.Contains(sim.World.Formations, f => f.Country == Blue && f.Order.Reason.Contains("nothing was holding", StringComparison.Ordinal));
        sim.Intervene(new Intervention(sim.World.Tick, "relation", "red/green", "war", 1));
        Assert.True(sim.World.FightsBeside(Blue, Green));
    }

    [Theory]
    [InlineData(9000, true)]
    [InlineData(0, false)]
    public void HowFarACountryGoesForAnAllyDependsOnItsCommitment(int commitment, bool attacks)
    {
        var s = Change(Blocs(), "blue-front", r => r with { Controller = "red" });
        // Red's main army is far behind its front, so green stays on the defensive but could retake this region.
        s = s with
        {
            Countries = [.. s.Countries.Select(c => c.Id == "green" ? c with { Objectives = [], AllianceCommitment = commitment } : c)],
            Formations = [s.Formations[3] with { Id = "r", Country = "red" }, .. Enumerable.Range(0, 6).Select(i => s.Formations[0] with { Id = "far" + i, Region = "red-home" }), .. new[] { "g1", "g2", "g3" }.Select(id => s.Formations[0] with { Id = id, Country = "green", Region = "blue-home" })],
        };
        var sim = new Simulator(s, 1);
        sim.Run(6);
        Assert.Equal(Stance.Defensive, sim.World.Countries[Green].Stance);
        Assert.Equal(attacks, sim.World.Events.All.Any(e => e.Kind == EventKind.AttackOrdered && e.Countries[0] == Green));
    }

    [Fact]
    public void ACountryWithoutAnArmySaysSo()
    {
        var sim = new Simulator(Blocs(), 1);
        sim.Run(48);
        var causes = sim.World.Events.All.Where(e => e.Kind == EventKind.StanceChanged && e.Countries[0] == Green).SelectMany(e => e.Causes).ToList();
        Assert.Contains(causes, c => c.Factor == "No army");
        Assert.DoesNotContain(causes, c => c.Factor is "Army worn down" or "No forces left");
    }

    [Fact]
    public void AFailedAttackNamesEveryAttacker()
    {
        var s = Change(Blocs(), "blue-front", r => r with { Fortification = 10_000, Terrain = Terrain.Mountains });
        s = s with { Formations = [s.Formations[0], s.Formations[0] with { Id = "k", Country = "black" }, .. Enumerable.Range(0, 3).Select(i => s.Formations[3] with { Id = "b" + i })] };
        var sim = new Simulator(s, 1);
        var w = sim.World;
        foreach (var f in w.Formations.Where(f => f.Country != Blue)) Orders.Issue(w, f, OrderKind.Attack, BlueFront, "Test.");
        while (w.Tick < 24 * 20 && w.Events.All.All(e => e.Kind != EventKind.AttackAbandoned)) sim.Step();
        var failed = w.Events.All.First(e => e.Kind == EventKind.AttackAbandoned);
        Assert.Equal("red and black break off the attack on blue-front", failed.Headline);
    }

    [Fact]
    public void ASharedDepotServesTheEmptiestFirstWhoeverTheyAre()
    {
        // Whichever country would be first in turn, the same division gets the little there is.
        for (int turn = 0; turn < 4; turn++)
        {
            var s = Change(Blocs(), "blue-home", r => r with { DepotCapacity = 300, DepotSharedWith = ["green"] });
            s = s with { Formations = [.. s.Formations.Take(3), s.Formations[3] with { Region = "blue-home", Supply = 5000 }, s.Formations[3] with { Id = "g", Country = "green", Region = "blue-home", Supply = 0 }] };
            var w = new Simulator(s, 1).World;
            w.Tick = turn * LogisticsSystem.DeliveryInterval;
            LogisticsSystem.Deliver(w);
            Assert.True(w.Formations[4].LastDelivery > 0);
            Assert.Equal(0, w.Formations[3].LastDelivery);
        }
    }

    [Fact]
    public void CommandsOnDifferentLevelsOfOneArmyAreUsedToEachOther()
    {
        var s = Blocs();
        HeadquartersDef Staff(string id, string? above) => new() { Id = id, Name = id, ShortName = id, Country = "red", Superior = above };
        s = s with
        {
            Headquarters = [Staff("top", null), Staff("front", "top"), Staff("army", "front"), Staff("other", null)],
            Formations = [s.Formations[0] with { Headquarters = "front" }, s.Formations[1] with { Headquarters = "army" }, s.Formations[2] with { Headquarters = "other" }, s.Formations[3]],
        };
        var w = new Simulator(s, 1).World;
        Assert.Equal(Fx.One, CombatModel.Coordination(w, w.Formations.Take(2)));
        Assert.Equal(Fx.One - s.Rules.DividedCommandPenalty, CombatModel.Coordination(w, w.Formations.Take(3)));
    }

    // ---- Pockets, guards and losses ---------------------------------------------------------

    /// <summary>The pocket is one region, or two that can still reach each other but nothing else.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ACutOffDefenceIsAttackedOnceItMustHaveWeakened(bool cutOff, bool twoRegions)
    {
        var s = Change(TestWorlds.Duel(), "blue-front", r => r with { Fortification = 6000, Terrain = Terrain.Urban });
        if (cutOff) s = Change(s, "blue-home", r => r with { Controller = "red" });
        // Blue does not try to break out. Two divisions are too few for a fresh defence.
        s = s with
        {
            Countries = [.. s.Countries.Select(c => c.Id == "blue" ? c with { AttackThreshold = 100_000 } : c with { AttackThreshold = 20_000 })],
            Formations = [s.Formations[0], s.Formations[1], s.Formations[2] with { Region = "red-home" }, s.Formations[3], s.Formations[3] with { Id = "b2" }, .. cutOff ? [] : new[] { s.Formations[3] with { Id = "b3", Region = "blue-home" } }],
        };
        if (twoRegions)
        {
            s = s with
            {
                Regions = [.. s.Regions, s.Regions[2] with { Id = "blue-mid", Name = "blue-mid" }],
                Connections = [.. s.Connections, s.Connections[0] with { A = "blue-front", B = "blue-mid" }],
                Formations = [.. s.Formations, s.Formations[3] with { Id = "mid", Region = "blue-mid" }],
            };
        }
        var sim = new Simulator(s, 1);
        sim.Run(24 * 3);
        Assert.DoesNotContain(sim.World.Events.All, e => e.Kind == EventKind.AttackOrdered);
        sim.Run(24 * 30);
        Assert.Equal(cutOff, sim.World.Events.All.Any(e => e.Kind == EventKind.AttackOrdered && e.Countries[0] == Red));
    }

    [Fact]
    public void ACapitalKeepsAGuardWhenTheFrontMovesOn()
    {
        var sim = new Simulator(Change(TestWorlds.Duel(), "red-home", r => r with { Capital = true }), 1);
        sim.Run(24 * 25);
        Assert.Contains(sim.World.Events.All, e => e.Kind == EventKind.RegionCaptured);
        Assert.Contains(sim.World.Formations, f => f.Country == Red && !f.Destroyed && f.Location == 0);
    }

    /// <summary>A wide front of an ally's headquarters must not leave someone else's capital empty.</summary>
    [Fact]
    public void AnAllysHeadquartersIsNoReasonToLeaveTheCapitalEmpty()
    {
        var s = Change(Blocs(), "blue-home", r => r with { Capital = true });
        s = s with
        {
            Rules = s.Rules with { CommandReach = 0 },
            Headquarters =
            [
                new() { Id = "staff", Name = "staff", ShortName = "staff", Country = "green", Sector = ["blue-front", "blue-home"] },
                new() { Id = "own", Name = "own", ShortName = "own", Country = "blue", Sector = ["blue-front"] },
            ],
            Formations = [.. s.Formations.Take(3), .. Enumerable.Range(0, 4).Select(i => s.Formations[3] with { Id = "b" + i, Headquarters = "own" }), .. Enumerable.Range(0, 3).Select(i => s.Formations[3] with { Id = "g" + i, Country = "green", Headquarters = "staff" })],
        };
        var sim = new Simulator(s, 1);
        sim.Run(24 * 4);
        Assert.Contains(sim.World.Formations, f => f.Country == Blue && (f.Order.Kind == OrderKind.Move ? f.Order.Target : f.Location) == 3);
    }

    [Fact]
    public void NamesContainingAndStayWhole()
    {
        var s = Blocs();
        s = s with { Countries = [.. s.Countries.Select(c => c.Id == "red" ? c with { Name = "Trinidad and Tobago" } : c)], Formations = [.. s.Formations, s.Formations[0] with { Id = "k", Country = "black" }] };
        var sim = new Simulator(s, 1);
        foreach (var f in sim.World.Formations.Where(f => f.Country != Blue)) Orders.Issue(sim.World, f, OrderKind.Attack, BlueFront, "Test.");
        sim.Run(2);
        Assert.Contains(sim.World.Events.All.Single(e => e.Kind == EventKind.BattleBegan).Causes, c => c.Detail.StartsWith("Trinidad and Tobago and black sent 4", StringComparison.Ordinal));
    }

    /// <summary>Everyone the defender loses in a battle is in its result, also those who surrender.</summary>
    [Fact]
    public void BattleLossesIncludeThoseWhoSurrender()
    {
        var sim = new Simulator(Change(TestWorlds.Duel(), "blue-home", r => r with { Controller = "red" }), 1);
        var w = sim.World;
        int before = w.Formations[3].Personnel;
        foreach (var f in w.Formations.Take(3)) Orders.Issue(w, f, OrderKind.Attack, BlueFront, "Test.");
        while (!w.Formations[3].Destroyed && w.Tick < 24 * 60) sim.Step();
        sim.Run(24 * 5);
        var won = w.Events.All.Single(e => e.Kind == EventKind.BattleWon);
        var lost = won.Changes.Single(c => c.Entity == "Defenders");
        Assert.Equal(before, int.Parse(new string([.. lost.To.Where(char.IsDigit)])));
    }
}
