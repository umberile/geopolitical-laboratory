using System.Numerics;
using GeoLab.Simulation;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Game.Tests;

/// <summary>The parts of the game that work without a window.</summary>
public class GameTests
{
    private static readonly ScenarioFile Scenario =
        ScenarioLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "scenarios", "test-theater.json"));

    private static long HoursAfter(SimulationDriver driver, int updates)
    {
        long before = driver.Simulator.World.Tick;
        for (int i = 0; i < updates; i++) driver.Update(1 / 60f);
        return driver.Simulator.World.Tick - before;
    }

    [Fact]
    public void TheClockStartsPausedAndPausingStopsIt()
    {
        var driver = new SimulationDriver(Scenario, 1, 0);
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
            var driver = new SimulationDriver(Scenario, 1, 0);
            driver.SetSpeed(speed);
            return HoursAfter(driver, 60);
        }).ToList();
        Assert.Equal(hours.Order().Distinct(), hours);
    }

    /// <summary>However the clock is driven, the world must match one that was simply run.</summary>
    [Fact]
    public void WatchingDoesNotChangeTheOutcome()
    {
        var driver = new SimulationDriver(Scenario, 9, 0);
        driver.SetSpeed(4);
        HoursAfter(driver, 45);
        driver.SetSpeed(1);
        HoursAfter(driver, 100);
        var plain = new Simulator(Scenario, 9);
        plain.Run(driver.Simulator.World.Tick);
        Assert.True(plain.World.Tick > 20);
        Assert.Equal(plain.StateHash(), driver.Simulator.StateHash());
    }

    [Fact]
    public void RestartingUsesTheNewSeedFromTheBeginning()
    {
        var driver = new SimulationDriver(Scenario, 1, 100);
        driver.Restart(2);
        Assert.True(driver.Paused);
        Assert.Equal(2UL, driver.Seed);
        Assert.Equal(new Simulator(Scenario, 2).StateHash(), driver.Simulator.StateHash());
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
