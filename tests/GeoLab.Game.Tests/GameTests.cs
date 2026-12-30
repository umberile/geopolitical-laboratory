using System.Numerics;
using GeoLab.Simulation;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game.Tests;

/// <summary>The parts of the game that work without a window.</summary>
public class GameTests
{
    private static readonly ScenarioFile Scenario =
        ScenarioLoader.Parse(BuiltIn.Scenario("test-theater.json"));

    private static long HoursAfter(SimulationDriver driver, int updates)
    {
        long before = driver.Simulator.World.Tick;
        for (int i = 0; i < updates; i++) driver.Update(1 / 60f);
        return driver.Simulator.World.Tick - before;
    }

    [Fact]
    public void TheClockStartsPausedAndPausingStopsIt()
    {
        var driver = new SimulationDriver(new Experiment(Scenario, 1));
        Assert.Equal(0, HoursAfter(driver, 120));
        driver.SetSpeed(2);
        Assert.InRange(HoursAfter(driver, 120), 11, 12);
        driver.Paused = true;
        Assert.Equal(0, HoursAfter(driver, 120));
    }

    [Fact]
    public void EachSpeedIsFasterThanTheLast()
    {
        var hours = Enumerable.Range(1, SimulationDriver.SpeedCount).Select(speed =>
        {
            var driver = new SimulationDriver(new Experiment(Scenario, 1));
            driver.SetSpeed(speed);
            return HoursAfter(driver, 60);
        }).ToList();
        Assert.Equal(hours.Order().Distinct(), hours);
    }

    /// <summary>However the clock is driven, the world must match one that was simply run.</summary>
    [Fact]
    public void WatchingDoesNotChangeTheOutcome()
    {
        var driver = new SimulationDriver(new Experiment(Scenario, 9));
        driver.SetSpeed(4);
        HoursAfter(driver, 45);
        driver.SetSpeed(1);
        HoursAfter(driver, 100);
        var plain = new Simulator(Scenario, 9);
        plain.Run(driver.Simulator.World.Tick);
        Assert.True(plain.World.Tick > 20);
        Assert.Equal(plain.StateHash(), driver.Simulator.StateHash());
    }

    [Theory]
    [InlineData("My war", "My war")]
    [InlineData("../../etc/passwd", "______etc_passwd")]
    [InlineData("a:b*c?", "a_b_c_")]
    [InlineData("nul", "nul_")]
    [InlineData("  ", "Untitled")]
    [InlineData("Ostfront Ä 1985", "Ostfront Ä 1985")]
    public void SaveNamesAreSafeOnEverySystem(string title, string expected) => Assert.Equal(expected, Library.FileName(title));

    [Fact]
    public void TheMenuListsScenariosByDateAndExplainsBrokenFiles()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "library-test"), scenarios = Path.Combine(root, "scenarios"), saves = Path.Combine(root, "saves");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var library = new Library(scenarios, saves);
        // With no folder beside it, the program still offers the scenarios it carries.
        Assert.Equal(BuiltIn.Scenarios, library.Scenarios().Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.All(library.Scenarios(), e => Assert.NotNull(e.Scenario));
        Assert.Empty(library.Saves());

        Directory.CreateDirectory(scenarios);
        // A file of the same name replaces a built-in scenario.
        foreach (string name in BuiltIn.Scenarios) File.WriteAllText(Path.Combine(scenarios, name), ScenarioLoader.Serialize(Scenario));
        File.WriteAllText(Path.Combine(scenarios, "b.json"), ScenarioLoader.Serialize(Scenario with { Name = "Old", Start = SimDate.Parse("-0479-08-01") }));
        File.WriteAllText(Path.Combine(scenarios, "c.json"), "{");
        var found = library.Scenarios();
        Assert.Equal(["Old", .. BuiltIn.Scenarios.Select(_ => "The Sarn Theater"), null], found.Select(e => e.Scenario?.Name));
        Assert.NotEmpty(found[^1].Problem);

        SaveFile.Write(library.PathFor("First"), new Experiment(Scenario, 1));
        File.WriteAllText(library.PathFor("Broken"), "nonsense");
        Assert.True(File.Exists(library.PathFor("First")));
        var listed = library.Saves();
        Assert.Equal("", listed.Single(s => s.Name == "First").Problem);
        Assert.NotEmpty(listed.Single(s => s.Name == "Broken").Problem);
        Directory.Delete(root, true);
    }

    /// <summary>Starting something new must never cost the player something old.</summary>
    [Fact]
    public void SessionsKeepSeparateAutosavesAndOnlyTheOldestAreRemoved()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "autosave-test");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var library = new Library(root, root);
        var e = new Experiment(Scenario, 1);
        SaveFile.Write(library.PathFor("Autosave"), e);
        var paths = Enumerable.Range(0, Library.AutosaveLimit + 3).Select(_ => library.NewAutosavePath()).ToList();
        Assert.Equal(paths.Count, paths.Distinct().Count());
        for (int i = 0; i < paths.Count; i++)
        {
            SaveFile.Write(paths[i], e);
            File.SetLastWriteTimeUtc(paths[i], new DateTime(2026, 1, 1).AddHours(i));
        }
        library.PruneAutosaves(paths[1], null);
        Assert.Equal([false, true, false, true], paths.Take(4).Select(File.Exists));
        Assert.Equal(Library.AutosaveLimit + 1, library.Saves().Count(s => s.Automatic));
        Assert.Equal("Autosave", library.Saves().Single(s => !s.Automatic).Name);
        Directory.Delete(root, true);
    }

    [Fact]
    public void EveryRegionCanBePickedAtItsCenter()
    {
        var w = new Simulator(Scenario, 1).World;
        var geometry = new MapGeometry(w);
        foreach (var r in w.Regions) Assert.Equal(r.Index, geometry.RegionAt(geometry.Regions[r.Index].Center));
        Assert.Equal(-1, geometry.RegionAt(new Vector2(-1e6f, -1e6f)));
    }

    [Fact]
    public void ConnectedRegionsShareABorderOnTheMap()
    {
        var w = new Simulator(Scenario, 1).World;
        var pairs = new MapGeometry(w).Borders.Where(b => b.B >= 0).Select(b => (Math.Min(b.A, b.B), Math.Max(b.A, b.B))).ToHashSet();
        foreach (Connection c in w.Connections) Assert.Contains((Math.Min(c.A, c.B), Math.Max(c.A, c.B)), pairs);
    }
}
