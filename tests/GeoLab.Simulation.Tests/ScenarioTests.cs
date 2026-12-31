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

    [Fact]
    public void DrawingDataAndHeadquartersAreCheckedToo()
    {
        var duel = TestWorlds.Duel();
        string All(ScenarioFile s) => string.Join('\n', ScenarioLoader.Validate(s));
        Assert.Equal("", All(duel));
        ScenarioFile Look(Func<PresentationDef, PresentationDef> change) => duel with { Presentation = change(duel.Presentation) };
        ScenarioFile First(Func<RegionDef, RegionDef> change) => duel with { Regions = [change(duel.Regions[0]), .. duel.Regions.Skip(1)] };
        Assert.Contains("backdrop land needs at least three", All(Look(p => p with { Backdrop = p.Backdrop with { Land = [[1, 2]] } })));
        Assert.Contains("center lies outside its polygon", All(First(r => r with { Center = [5000, 5000] })));
        Assert.Contains("beyond 1,000,000", All(First(r => r with { Islands = [[0, 0, 2_000_000, 0, 0, 5]] })));
        HeadquartersDef Staff(string id, string country, string? above) => new() { Id = id, Name = id, ShortName = id, Country = country, Superior = above };
        Assert.Contains("neither its country nor an ally", All(duel with { Headquarters = [Staff("a", "red", null), Staff("b", "blue", "a")] }));
    }

    [Fact]
    public void FilesWithColoursOfTheFirstLookStillOpen()
    {
        string json = ScenarioLoader.Serialize(TestWorlds.Duel());
        Assert.DoesNotContain("\"water\"", json);
        int at = json.IndexOf("\"banner\"", StringComparison.Ordinal);
        ScenarioLoader.Parse(json.Insert(at, "\"water\": \"#0C1318\", \"land\": \"#2A3236\", \"ink\": \"#E8E2D0\", \"accent\": \"#D9A441\", "));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{ "formatVersion": 3, "id": "x", "unknownThing": 3 }""")]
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
        var error = Assert.Throws<ScenarioException>(() => ScenarioLoader.Parse("""{ "formatVersion": 4, "weather": [] }"""));
        Assert.Equal(["formatVersion is 4; this build reads 3."], error.Problems);
    }

    [Fact]
    public void NewerFormatsAreRefused()
    {
        var problems = ScenarioLoader.Validate(TestWorlds.Duel() with { FormatVersion = 99 });
        Assert.Equal(["formatVersion is 99; this build reads 3."], problems);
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
