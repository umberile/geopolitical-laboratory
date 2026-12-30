using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Tests;

/// <summary>Properties that must hold in every run, checked over many seeds.</summary>
public class IntegrityTests
{
    public static TheoryData<int> Seeds => [.. Enumerable.Range(1, 12)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void WorldStaysConsistent(int seed)
    {
        var sim = new Simulator(TestWorlds.Theater, (ulong)seed);
        var w = sim.World;
        for (int hour = 0; hour < 90 * 24; hour++)
        {
            sim.Step();
            foreach (var f in w.Formations)
            {
                if (f.Destroyed)
                {
                    Assert.Equal(0, f.Personnel);
                    continue;
                }
                Assert.All(new[] { f.Organization, f.Morale, f.Fatigue, f.Readiness, f.Experience, f.LastDelivery }, v => Assert.InRange(v, 0, Fx.One));
                Assert.InRange(f.Personnel, 1, f.Template.Personnel);
                Assert.InRange(f.Fuel, 0, f.FuelCapacity);
                Assert.InRange(f.Ammo, 0, f.AmmoCapacity);
                Assert.True(w.CanEnterFreely(f.Country, f.Location) || f.Retreating,
                    $"{f.Name} is in enemy-held {w.Regions[f.Location].Name} with order {f.Order.Kind} at hour {hour}.");
                Assert.True(!f.Retreating || f.NextRegion >= 0, $"{f.Name} is ordered to retreat but has nowhere to go at hour {hour}.");
                int[] authorized = f.Template.Equipment.ToArray();
                for (int i = 0; i < 3; i++)
                {
                    Assert.True(f.Equipment[i] >= 0 && f.Damaged[i] >= 0 && f.Equipment[i] + f.Damaged[i] <= authorized[i]);
                }
            }
            foreach (var c in w.Countries)
            {
                Assert.True(c.Fuel >= 0 && c.Ammo >= 0 && c.Manpower >= 0);
                Assert.InRange(c.WarSupport, 0, Fx.One);
            }
            Assert.All(w.Regions, r => Assert.InRange(r.Infrastructure, 0, r.Def.Infrastructure));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void EveryoneIsAccountedFor(int seed)
    {
        var scenario = TestWorlds.Theater with { Countries = TestWorlds.Theater.Countries.Select(c => c with { ManpowerPerDay = 0 }).ToList() };
        var sim = new Simulator(scenario, (ulong)seed);
        long[] People() => sim.World.Countries
            .Select(c => c.Manpower + c.Casualties + sim.World.Formations.Where(f => f.Country == c.Index).Sum(f => (long)f.Personnel)).ToArray();
        var before = People();
        sim.Run(90 * 24);
        Assert.Equal(before, People());
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void EveryEventExplainsItself(int seed)
    {
        var sim = new Simulator(TestWorlds.Theater, (ulong)seed);
        sim.Run(60 * 24);
        var events = sim.World.Events.All;
        Assert.Contains(events, e => e.Kind == EventKind.FormationRetreated);
        foreach (var e in events)
        {
            Assert.NotEmpty(e.Headline);
            Assert.NotEmpty(e.Causes);
            Assert.All(e.Causes, c => Assert.True(c.Factor.Length > 0 && c.Detail.Length > 0));
            Assert.All(e.CausedBy, cause => Assert.InRange(cause, 0, e.Id - 1));
            Assert.True(e.Countries.Count > 0);
            if (e.Kind is EventKind.FormationRetreated or EventKind.FormationDestroyed or EventKind.RegionCaptured or EventKind.RegionLiberated)
            {
                Assert.NotEmpty(e.Formations);
                Assert.NotEmpty(e.Regions);
                Assert.NotEmpty(e.Changes);
            }
            if (e.Kind == EventKind.FormationRetreated) Assert.NotEmpty(e.CausedBy);
        }
        Assert.All(sim.World.Formations, f => Assert.NotEmpty(f.Order.Reason));
    }

    [Fact]
    public void AYearOfWarRunsToCompletion()
    {
        var sim = new Simulator(TestWorlds.Theater, 5);
        sim.Run(365 * 24);
        Assert.Equal(365 * 24, sim.World.Tick);
    }
}
