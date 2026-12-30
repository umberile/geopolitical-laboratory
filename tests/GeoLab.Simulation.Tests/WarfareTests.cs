using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Tests;

public class WarfareTests
{
    [Fact]
    public void FormationsFightAndTakeGroundOnTheirOwn()
    {
        var sim = new Simulator(TestWorlds.Duel(), 1);
        sim.Run(15 * 24);
        var events = sim.World.Events.All;
        var capture = events.First(e => e.Kind == EventKind.RegionCaptured);
        Assert.Equal("red captures blue-front", capture.Headline);

        // The capture can be traced back through the battle to the order and the leadership's decision.
        var chain = new List<EventKind>();
        for (var e = capture; ; e = events[e.CausedBy[0]])
        {
            chain.Add(e.Kind);
            if (e.CausedBy.Count == 0) break;
        }
        Assert.Equal([EventKind.RegionCaptured, EventKind.BattleWon, EventKind.BattleBegan, EventKind.AttackOrdered, EventKind.StanceChanged], chain);
    }

    [Fact]
    public void FightingConsumesSuppliesAndPeople()
    {
        var sim = new Simulator(TestWorlds.Duel(), 1);
        while (sim.World.Battles.Count == 0) sim.Step();
        var unit = sim.World.Formations[0];
        long ammo = unit.Supplies[TestWorlds.Ammo], fuel = unit.Supplies[TestWorlds.Fuel];
        int personnel = unit.Personnel, organization = unit.Organization;
        // Two hours, so no delivery can arrive in between.
        sim.Run(2);
        Assert.True(unit.InBattle);
        Assert.True(unit.Supplies[TestWorlds.Ammo] < ammo && unit.Supplies[TestWorlds.Fuel] < fuel);
        Assert.True(unit.Personnel < personnel && unit.Organization < organization);
    }

    [Fact]
    public void SameAttackFailsWithoutSupplies()
    {
        int Taken(int stock)
        {
            var sim = new Simulator(TestWorlds.Duel(stock), 1);
            sim.Run(15 * 24);
            return sim.World.Regions.Count(r => r.Controller == 0) - 2;
        }
        Assert.True(Taken(100_000) >= 1);
        Assert.Equal(0, Taken(0));
    }

    [Fact]
    public void AttackAlreadyUnderWayStallsWhenAmmunitionRunsOut()
    {
        // Blue is dug in behind strong defences, so the battle outlasts red's carried ammunition.
        var duel = TestWorlds.Duel();
        duel = duel with { Regions = duel.Regions.Select(r => r.Id == "blue-front" ? r with { Fortification = 4000 } : r).ToList() };
        var sim = new Simulator(duel, 1);
        while (sim.World.Battles.Count == 0) sim.Step();
        long now = sim.World.Tick;
        foreach (string id in new[] { "r1", "r2", "r3" }) sim.Intervene(new Intervention(now, "formation", id, "supply:ammo", 200));
        sim.Intervene(new Intervention(now, "country", "red", "supply:ammo", 0));
        sim.Run(5 * 24);
        var stalled = sim.World.Events.All.First(e => e.Kind == EventKind.AttackAbandoned);
        Assert.Contains(stalled.Causes, c => c.Factor == "Out of ammunition");
        Assert.Equal(1, sim.World.Regions[2].Controller);
    }

    [Fact]
    public void NumbersAloneDoNotDecideBattles()
    {
        var world = new Simulator(TestWorlds.Duel(), 1).World;
        var factors = new int[CombatModel.FactorCount(world)];
        long fresh = CombatModel.AttackPower(world, world.Formations[0], 2, factors);

        var spent = new Simulator(TestWorlds.Duel(), 1);
        spent.Intervene(new Intervention(0, "formation", "r1", "organization", 1000));
        spent.Intervene(new Intervention(0, "formation", "r1", "fatigue", 9000));
        spent.Intervene(new Intervention(0, "formation", "r1", "supply:ammo", 100));
        long worn = CombatModel.AttackPower(spent.World, spent.World.Formations[0], 2, factors);
        Assert.True(worn * 3 < fresh, $"A spent division still has {worn} of {fresh} power.");
    }

    [Fact]
    public void WithoutAWarNobodyFights()
    {
        var sim = new Simulator(TestWorlds.Duel(war: false), 1);
        sim.Run(90 * 24);
        Assert.DoesNotContain(sim.World.Events.All, e => e.Kind != EventKind.StanceChanged);
        Assert.All(sim.World.Regions, r => Assert.Equal(r.Owner, r.Controller));
        Assert.All(sim.World.Countries, c => Assert.Equal(0, c.Casualties));
    }

    [Fact]
    public void EndingTheWarEndsTheFighting()
    {
        var sim = new Simulator(TestWorlds.Duel(), 1);
        while (sim.World.Battles.Count == 0) sim.Step();
        sim.Intervene(new Intervention(sim.World.Tick, "relation", "red/blue", "war", 0));
        sim.Run(48);
        Assert.Empty(sim.World.Battles);
        Assert.DoesNotContain(sim.World.Formations, f => f.Order.Kind == OrderKind.Attack);
        long casualties = sim.World.Countries.Sum(c => c.Casualties);
        sim.Run(240);
        Assert.Equal(casualties, sim.World.Countries.Sum(c => c.Casualties));
    }

    [Fact]
    public void CommandsPlanFromEstimatesThatCanBeWrong()
    {
        var world = new Simulator(TestWorlds.Theater, 1);
        world.Run(24);
        var w = world.World;
        var varn = w.Countries[0];
        var errors = w.Regions.Where(r => w.Hostile(0, r.Controller)).Select(r =>
        {
            long actual = w.FormationsIn(r.Index).Sum(f => CombatModel.BasePower(w, f, false));
            return Math.Abs(varn.EnemyEstimate[r.Index] - actual);
        });
        Assert.Contains(errors, e => e > 500);
    }
}
