using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Tests;

public class ScenarioTests
{
    [Fact]
    public void ScenarioSurvivesSavingAndLoading()
    {
        string json = ScenarioLoader.Serialize(TestWorlds.Theater);
        Assert.Equal(json, ScenarioLoader.Serialize(ScenarioLoader.Parse(json)));
    }

    [Fact]
    public void EveryMistakeIsReportedAtOnce()
    {
        var duel = TestWorlds.Duel();
        var broken = duel with
        {
            Formations = [duel.Formations[0] with { Region = "nowhere" }, duel.Formations[0] with { Morale = 20_000 }],
            Connections = [.. duel.Connections, new() { A = "blue-home", B = "blue-front", LengthKm = 10, Capacity = 10 }],
        };
        var problems = ScenarioLoader.Validate(broken);
        Assert.Contains(problems, p => p.Contains("'nowhere'"));
        Assert.Contains(problems, p => p.Contains("morale is 20000"));
        Assert.Contains(problems, p => p.Contains("'r1' is used twice"));
        Assert.Contains(problems, p => p.Contains("listed twice"));
        Assert.Throws<ScenarioException>(() => new Simulator(broken, 1));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "formatVersion": 1, "id": "x", "unknownThing": 3 }""")]
    public void UnusableFilesAreRejectedClearly(string json) => Assert.Throws<ScenarioException>(() => ScenarioLoader.Parse(json));

    [Theory]
    [InlineData("\"alliances\": null")]
    [InlineData("\"rules\": null")]
    [InlineData("\"countries\": [null]")]
    [InlineData("\"wars\": [null]")]
    public void NullsAreReportedInsteadOfCrashing(string change)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(ScenarioLoader.Serialize(TestWorlds.Duel()))!.AsObject();
        foreach (var (key, value) in System.Text.Json.Nodes.JsonNode.Parse("{" + change + "}")!.AsObject().ToList()) node[key] = value?.DeepClone();
        Assert.Throws<ScenarioException>(() => ScenarioLoader.Parse(node.ToJsonString()));
    }

    [Fact]
    public void FilesFromANewerVersionSaySoEvenWithUnknownFields()
    {
        var error = Assert.Throws<ScenarioException>(() => ScenarioLoader.Parse("""{ "formatVersion": 2, "weather": [] }"""));
        Assert.Equal(["formatVersion is 2; this build reads 1."], error.Problems);
    }

    [Fact]
    public void NewerFormatsAreRefused()
    {
        var problems = ScenarioLoader.Validate(TestWorlds.Duel() with { FormatVersion = 99 });
        Assert.Equal(["formatVersion is 99; this build reads 1."], problems);
    }

    [Fact]
    public void AlliesCannotStartAtWar()
    {
        var problems = ScenarioLoader.Validate(TestWorlds.Duel() with { Alliances = [new() { Name = "Odd", Members = ["red", "blue"] }] });
        Assert.Contains(problems, p => p.Contains("both allied and at war"));
    }

    [Fact]
    public void ScenariosCanOverrideRules()
    {
        var harmless = TestWorlds.Duel() with { Rules = new RulesDef { PersonnelLoss = 0 } };
        var sim = new Simulator(ScenarioLoader.Parse(ScenarioLoader.Serialize(harmless)), 1);
        while (sim.World.Battles.Count == 0) sim.Step();
        sim.Run(12);
        Assert.All(sim.World.Countries, c => Assert.Equal(0, c.Casualties));
    }

    [Theory]
    [InlineData("formation", "r1", "morale", 10_001, "between")]
    [InlineData("formation", "ghost", "morale", 1, "no formation 'ghost'")]
    [InlineData("country", "red", "luck", 1, "no editable field 'luck'")]
    [InlineData("relation", "red/red", "war", 1, "two different country ids")]
    public void BadInterventionsAreRefusedAndNotRecorded(string kind, string target, string field, long value, string expected)
    {
        var sim = new Simulator(TestWorlds.Duel(), 1);
        ulong before = sim.StateHash();
        var error = Assert.Throws<ArgumentException>(() => sim.Intervene(new Intervention(0, kind, target, field, value)));
        Assert.Contains(expected, error.Message);
        Assert.Empty(sim.InterventionLog);
        Assert.Equal(before, sim.StateHash());
    }
}
