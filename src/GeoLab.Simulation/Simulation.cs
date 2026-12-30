using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Simulation;

/// <summary>
/// A running world. One step is one simulated hour. Nothing here knows about frames, windows or
/// wall-clock time.
/// </summary>
public sealed class Simulator
{
    /// <summary>Raise this whenever a change can alter outcomes: old replays then stop matching.</summary>
    public const int Version = 4;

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
        Entering?.Invoke("Economy");
        if (w.Tick % 24 == 0 && w.Tick > 0) EconomySystem.Daily(w);
        Entering?.Invoke("Intelligence");
        if (w.Tick % 6 == 0) IntelligenceSystem.Step(w);
        Entering?.Invoke("Politics");
        if (w.Tick % 24 == 0 && w.Tick > 0)
        {
            PoliticsSystem.Daily(w);
            NuclearSystem.Daily(w);
            // Leaders who find themselves at war today need reports on the new enemy before they decide.
            // Looking twice in the same hour shows the same picture, so this changes nothing on other days.
            if (w.HasPolitics) IntelligenceSystem.Step(w);
        }
        Entering?.Invoke("Leadership");
        if (w.Tick % 24 == 0) foreach (var c in w.Countries) StrategicAi.Review(w, c);
        Entering?.Invoke("Theater command");
        if (w.Tick % 6 == 0) foreach (var c in w.Countries) OperationalAi.Plan(w, c);

        Entering?.Invoke("Air power");
        if (w.Tick % AirSystem.Interval == 0) AirSystem.Step(w);
        Entering?.Invoke("Withdrawal");
        WithdrawalSystem.Step(w);
        Entering?.Invoke("Combat");
        CombatSystem.Step(w);
        Entering?.Invoke("Movement");
        MovementSystem.Step(w);
        WithdrawalSystem.Step(w); // Regions may have changed hands under someone.
        Entering?.Invoke("Logistics");
        LogisticsSystem.Consume(w);
        if (w.Tick % LogisticsSystem.DeliveryInterval == 3) LogisticsSystem.Deliver(w);
        Entering?.Invoke("Recovery");
        RecoverySystem.Hourly(w);
        if (w.Tick % 24 == 12) RecoverySystem.Daily(w);
        Entering?.Invoke("");
        w.Tick++;
    }

    /// <summary>Told the name of each system as it begins, and an empty name at the end. For measuring only.</summary>
    public Action<string>? Entering { get; set; }

    /// <summary>A fingerprint of everything that can influence the future, plus the event history.</summary>
    public ulong StateHash()
    {
        var s = new HashStream();
        s.Number(Version);
        WorldState.Pass(World, s);
        s.Number((long)World.Events.Hash);
        return s.Value;
    }

    /// <summary>Remembers this hour, so that <see cref="Restore"/> can return to it.</summary>
    public Checkpoint Capture()
    {
        var s = new WriteStream();
        WorldState.Pass(World, s);
        return new Checkpoint(World.Tick, StateHash(), World.Events.All.Count, _interventions.Count, s.ToArray());
    }

    /// <summary>
    /// Returns to a remembered hour. The history and log must be the ones the checkpoint was taken
    /// from, and may continue past it.
    /// </summary>
    public void Restore(Checkpoint c, IReadOnlyList<SimEvent> history, IReadOnlyList<Intervention> log)
    {
        if (c.Events > history.Count || c.Interventions > log.Count) throw new InvalidDataException("The checkpoint does not belong to this history.");
        var kept = log.Take(c.Interventions).ToList();
        var s = new ReadStream(c.State);
        WorldState.Pass(World, s);
        World.Events.Restore(history, c.Events);
        _interventions.Clear();
        _interventions.AddRange(kept);
        if (!s.AtEnd || StateHash() != c.Hash) throw new InvalidDataException($"The checkpoint at hour {c.Tick} does not rebuild the world it was taken from.");
    }

    private void AnnounceWar(WarDef war)
    {
        int a = World.Countries.First(c => c.Def.Id == war.Attacker).Index;
        int b = World.Countries.First(c => c.Def.Id == war.Defender).Index;
        var causes = new List<EventCause> { new("Starting condition", "The scenario begins with this war under way.", Fx.One) };
        int[] others = World.DrawnInto(a, b);
        if (others.Length > 0) causes.Add(new("Mutual defence", $"Alliances bind {string.Join(", ", others.Select(o => World.Countries[o].Name))} to join in.", 8000));
        int id = World.Events.Add(new SimEvent
        {
            Id = World.Events.NextId, Tick = 0, Kind = EventKind.WarBegan, Importance = 3,
            Headline = $"{World.Countries[a].Name} is at war with {World.Countries[b].Name}",
            Countries = [a, b, .. others],
            Causes = causes,
        });
        if (World.OpenWars.Find(k => k.Attacker == a && k.Defender == b) is { } begun) begun.StartEvent = id;
    }
}
