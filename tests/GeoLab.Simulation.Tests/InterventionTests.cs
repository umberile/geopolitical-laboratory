using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Tests;

/// <summary>Everything the player can change does what its label says, and nothing else.</summary>
public class InterventionTests
{
    public static IEnumerable<object[]> Fields => new[] { "formation", "country", "region" }.SelectMany(k => Interventions.FieldsOf(new Simulator(TestWorlds.Theater, 1).World, k)).Select(f => new object[] { f.Kind, f.Name });

    private static readonly Dictionary<string, string> Targets = new() { ["formation"] = "1-arm", ["country"] = "korvia", ["region"] = "ravn" };

    [Theory]
    [MemberData(nameof(Fields))]
    public void EachFieldChangesOnlyItself(string kind, string name)
    {
        var sim = new Simulator(TestWorlds.Theater, 1);
        var w = sim.World;
        var field = Interventions.FieldsOf(w, kind).Single(f => f.Name == name);
        long value = field.Max > 100_000 ? 7 : 3210;
        var others = Interventions.FieldsOf(w, kind).Where(f => f != field).ToDictionary(f => f.Name, f => Interventions.Read(w, kind, Targets[kind], f.Name));
        sim.Intervene(new Intervention(0, kind, Targets[kind], name, value));

        Assert.Equal(value, Interventions.Read(w, kind, Targets[kind], name));
        foreach (var (other, before) in others) Assert.Equal(before, Interventions.Read(w, kind, Targets[kind], other));

        // Read through the world itself, in case reading and writing are wrong in the same way.
        var c = w.Countries.Single(c => c.Def.Id == "korvia");
        var f = w.Formations.Single(f => f.Def.Id == "1-arm");
        var r = w.Regions.Single(r => r.Def.Id == "ravn");
        long actual = (kind, name) switch
        {
            ("formation", "organization") => f.Organization,
            ("formation", "morale") => f.Morale,
            ("formation", "fatigue") => f.Fatigue,
            ("formation", "readiness") => f.Readiness,
            ("formation", "training") => f.Training,
            ("formation", "supply:fuel") => f.Supplies[TestWorlds.Fuel] / 1000,
            ("formation", "supply:ammo") => f.Supplies[TestWorlds.Ammo] / 1000,
            ("country", "warSupport") => c.WarSupport,
            ("country", "casualtyTolerance") => c.CasualtyTolerance,
            ("country", "aggression") => c.Aggression,
            ("country", "attackThreshold") => c.AttackThreshold,
            ("country", "intelligenceReliability") => c.IntelligenceReliability,
            ("country", "allianceCommitment") => c.AllianceCommitment,
            ("country", "supply:fuel") => c.Supplies[TestWorlds.Fuel] / 1000,
            ("country", "supply:ammo") => c.Supplies[TestWorlds.Ammo] / 1000,
            ("region", "infrastructure") => r.Infrastructure,
            ("region", "fortification") => r.Fortification,
            _ => throw new NotSupportedException($"Add {kind} {name} to this test."),
        };
        Assert.Equal(value, actual);

        Assert.NotNull(Interventions.Problem(w, new Intervention(0, kind, Targets[kind], name, field.Max + 1)));
        Assert.NotNull(Interventions.Problem(w, new Intervention(0, kind, Targets[kind], name, field.Min - 1)));
    }

    [Fact]
    public void FormationsCannotCarryMoreThanTheirCapacity()
    {
        var sim = new Simulator(TestWorlds.Theater, 1);
        var f = sim.World.Formations.Single(f => f.Def.Id == "1-arm");
        sim.Intervene(new Intervention(0, "formation", "1-arm", "supply:fuel", 1_000_000));
        sim.Intervene(new Intervention(0, "formation", "1-arm", "supply:ammo", 1_000_000));
        Assert.Equal([f.Capacity(0), f.Capacity(1)], f.Supplies);
    }

    [Fact]
    public void WarAndPeaceApplyToBothSides()
    {
        var sim = new Simulator(TestWorlds.Theater, 1);
        var w = sim.World;
        int korvia = w.Countries.Single(c => c.Def.Id == "korvia").Index, lethe = w.Countries.Single(c => c.Def.Id == "lethe").Index;
        sim.Intervene(new Intervention(0, "relation", "korvia/lethe", "war", 1));
        Assert.True(w.Hostile(korvia, lethe) && w.Hostile(lethe, korvia));
        sim.Intervene(new Intervention(0, "relation", "lethe/korvia", "war", 0));
        Assert.False(w.Hostile(korvia, lethe) || w.Hostile(lethe, korvia));
    }

    [Fact]
    public void ImpossibleChangesAreRefused()
    {
        var sim = new Simulator(TestWorlds.Theater, 1);
        var f = sim.World.Formations.Single(f => f.Def.Id == "1-arm");
        Assert.Contains("allies", Interventions.Problem(sim.World, new Intervention(0, "relation", "korvia/drosk", "war", 1)));
        Assert.Null(Interventions.Problem(sim.World, new Intervention(0, "formation", "1-arm", "morale", 1)));
        f.Destroyed = true;
        Assert.Contains("destroyed", Interventions.Problem(sim.World, new Intervention(0, "formation", "1-arm", "morale", 1)));
        Assert.NotNull(Interventions.Problem(sim.World, new Intervention(0, "country", "korvia", "colour", 1)));
        Assert.NotNull(Interventions.Problem(sim.World, new Intervention(0, "relation", "korvia/korvia", "war", 1)));
    }
}
