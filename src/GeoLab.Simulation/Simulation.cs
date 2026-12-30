using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation;

/// <summary>
/// A running world. One step is one simulated hour. Nothing here knows about frames, windows or
/// wall-clock time.
/// </summary>
public sealed class Simulator
{
    /// <summary>Raise this whenever a change can alter outcomes: old replays then stop matching.</summary>
    public const int Version = 1;

    private readonly List<Intervention> _interventions = [];

    public World World { get; }

    /// <summary>Every accepted intervention, in the order it applies.</summary>
    public IReadOnlyList<Intervention> InterventionLog => _interventions;

    public Simulator(ScenarioFile scenario, ulong seed)
    {
        World = WorldBuilder.Build(scenario, seed);
        foreach (var war in scenario.Wars) AnnounceWar(war);
        foreach (var c in World.Countries) LogisticsSystem.UpdateReach(World, c);
    }

    /// <summary>Rebuilds a world from its starting conditions and recorded interventions.</summary>
    public static Simulator Replay(ScenarioFile scenario, ulong seed, IEnumerable<Intervention> log, long untilTick)
    {
        var sim = new Simulator(scenario, seed);
        var pending = new Queue<Intervention>(log);
        while (true)
        {
            while (pending.TryPeek(out var next) && next.Tick <= sim.World.Tick) sim.Intervene(pending.Dequeue());
            if (sim.World.Tick >= untilTick) return sim;
            sim.Step();
        }
    }

    /// <summary>Applies a change now and records it. The world must be at the intervention's tick.</summary>
    public void Intervene(Intervention i)
    {
        if (i.Tick != World.Tick) throw new ArgumentException($"The intervention is for hour {i.Tick}, but the world is at hour {World.Tick}.");
        if (Interventions.Problem(World, i) is { } problem) throw new ArgumentException(problem);
        Interventions.Apply(World, i);
        _interventions.Add(i);
    }

    public void Run(long hours)
    {
        for (long i = 0; i < hours; i++) Step();
    }

    /// <summary>Advances the world by one hour. The order of systems is part of the simulation's rules.</summary>
    public void Step()
    {
        var w = World;
        if (w.Tick % 24 == 0 && w.Tick > 0) EconomySystem.Daily(w);
        if (w.Tick % 6 == 0) IntelligenceSystem.Step(w);
        if (w.Tick % 24 == 0) foreach (var c in w.Countries) StrategicAi.Review(w, c);
        if (w.Tick % 6 == 0) foreach (var c in w.Countries) OperationalAi.Plan(w, c);

        WithdrawalSystem.Step(w);
        CombatSystem.Step(w);
        MovementSystem.Step(w);
        WithdrawalSystem.Step(w); // Regions may have changed hands under someone.
        LogisticsSystem.Consume(w);
        if (w.Tick % LogisticsSystem.DeliveryInterval == 3) LogisticsSystem.Deliver(w);
        RecoverySystem.Hourly(w);
        if (w.Tick % 24 == 12) RecoverySystem.Daily(w);
        w.Tick++;
    }

    /// <summary>A fingerprint of everything that can influence the future, plus the event history.</summary>
    public ulong StateHash()
    {
        var w = World;
        var h = new StateHasher();
        h.Add(Version);
        h.Add((long)w.Seed);
        h.Add(w.Tick);
        h.Add((long)w.NextBattleId);
        h.Add(w.LastControlEvent);
        h.Add(w.LastControlTick);
        foreach (var r in w.Regions)
        {
            h.Add(r.Controller);
            h.Add(r.Infrastructure);
            h.Add(r.Fortification);
        }
        foreach (var c in w.Countries)
        {
            h.Add([c.WarSupport, c.CasualtyTolerance, c.Aggression, c.AttackThreshold, c.IntelligenceReliability, c.AllianceCommitment]);
            h.Add([c.Fuel, c.Ammo, c.Manpower, c.Casualties, c.CasualtiesYesterday, c.CasualtiesAtLastReview]);
            h.Add([(int)c.Stance, c.Objective, c.PerceivedRatio, c.StanceEvent, c.ObjectiveEvent]);
            h.Add(c.EquipmentStock);
            h.Add(c.EquipmentRemainder);
            h.Add(c.EnemyEstimate);
            h.Add(c.EstimateTick);
            h.Add(c.SetbackTick);
            h.Add(c.SupplyReach);
            for (int other = 0; other < w.Countries.Length; other++)
            {
                h.Add(w.AtWar[c.Index, other]);
                h.Add(w.Allied[c.Index, other]);
            }
        }
        foreach (var f in w.Formations)
        {
            h.Add(f.Destroyed);
            h.Add(f.InBattle);
            h.Add(f.Connected);
            h.Add([f.Location, f.NextRegion, f.ProgressMeters, f.Personnel, f.Entrenchment]);
            h.Add([(int)f.Order.Kind, f.Order.Target, f.Order.EventId, (int)f.Supply, f.LastDelivery]);
            h.Add(f.Order.IssuedTick);
            h.Add(f.Order.Reason);
            h.Add(f.SupplyConstraint);
            h.Add([f.Organization, f.Morale, f.Fatigue, f.Readiness, f.Training, f.Experience, f.Maintenance]);
            h.Add(f.Equipment);
            h.Add(f.Damaged);
            h.Add(f.LossRemainder);
            h.Add(f.Fuel);
            h.Add(f.Ammo);
        }
        foreach (var b in w.Battles)
        {
            h.Add([b.Id, b.Region, b.Hours, b.UnfavorableHours, b.Ratio, b.AttackerLosses, b.DefenderLosses, b.LastAttackerCountry]);
            h.Add(b.Breakthrough);
            h.Add(b.AttackPower);
            h.Add(b.DefensePower);
            h.Add(b.OutcomeEvents);
            h.Add([.. b.AttackerQuits.Select(q => q.Weight)]);
            h.Add([.. b.AllAttackers, -1, .. b.AllDefenders]);
            h.Add([b.StartTick, b.AttackPowerSum, b.DefensePowerSum, .. b.AttackFactorSum, .. b.DefenseFactorSum]);
        }
        h.Add((long)w.Events.Hash);
        return h.Value;
    }

    private void AnnounceWar(WarDef war)
    {
        int a = World.Countries.First(c => c.Def.Id == war.Attacker).Index;
        int b = World.Countries.First(c => c.Def.Id == war.Defender).Index;
        World.Events.Add(new SimEvent
        {
            Id = World.Events.NextId, Tick = 0, Kind = EventKind.WarBegan, Importance = 3,
            Headline = $"{World.Countries[a].Name} is at war with {World.Countries[b].Name}",
            Countries = [a, b],
            Causes = [new EventCause("Starting condition", "The scenario begins with this war under way.", Fx.One)],
        });
    }
}
