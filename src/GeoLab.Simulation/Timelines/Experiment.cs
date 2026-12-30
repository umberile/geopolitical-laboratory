using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Timelines;

/// <summary>
/// One scenario and every timeline explored in it, with a single world that can be moved to any hour
/// of any of them. Recorded history is never rewritten: changing the past starts a new timeline.
/// </summary>
public sealed class Experiment
{
    public const int NameLimit = 48;

    private readonly List<Timeline> _timelines = [];
    private int _nextId;

    public Experiment(ScenarioFile scenario, ulong seed)
    {
        Scenario = scenario;
        Simulator = new Simulator(scenario, seed);
        Current = Begin("Original", seed);
    }

    private Experiment(ScenarioFile scenario, List<Timeline> timelines, int nextId, int current, long tick)
    {
        Scenario = scenario;
        _timelines = timelines;
        _nextId = nextId;
        Current = timelines.Find(t => t.Id == current) ?? throw new InvalidDataException("The save does not say which timeline was open.");
        Simulator = new Simulator(scenario, Current.Seed);
        Return(tick);
    }

    internal static Experiment Reopen(ScenarioFile scenario, List<Timeline> timelines, int nextId, int current, long tick) =>
        new(scenario, timelines, nextId, current, tick);

    public ScenarioFile Scenario { get; }
    /// <summary>The world as it is at the hour being watched. The same object throughout.</summary>
    public Simulator Simulator { get; }
    public IReadOnlyList<Timeline> Timelines => _timelines;
    public Timeline Current { get; private set; }
    public long Tick => Simulator.World.Tick;
    /// <summary>True while watching hours that have already been simulated.</summary>
    public bool Rewound => Tick < Current.End;
    /// <summary>Changes with every jump, so that views know to forget what they were showing.</summary>
    public int Jumps { get; private set; }

    /// <summary>
    /// Rises whenever something worth saving happens: a new hour, a change, or a timeline started,
    /// renamed or deleted. Looking at hours that already exist does not count.
    /// </summary>
    public long Revision { get; private set; }

    internal int NextId => _nextId;

    /// <summary>Moves one hour forward, repeating recorded interventions where history already exists.</summary>
    public void Step()
    {
        Simulator.Step();
        if (Tick > Current.End)
        {
            Current.End = Tick;
            Revision++;
            Remember();
            if (Tick % Current.Interval == 0) Current.Add(Simulator.Capture());
        }
        else if (Tick % Current.Interval == 0 && Current.Before(Tick) is { } c && c.Tick == Tick && c.Hash != Simulator.StateHash())
        {
            throw new InvalidOperationException($"Replaying '{Current.Name}' gave a different world at hour {Tick}. This is a fault in the simulation.");
        }
        ApplyRecorded();
    }

    /// <summary>Moves to any hour already simulated in the current timeline.</summary>
    public void GoTo(long tick)
    {
        if (tick < 0 || tick > Current.End) throw new ArgumentOutOfRangeException(nameof(tick), $"This timeline covers hours 0 to {Current.End}.");
        if (tick == Tick) return;
        Return(tick);
    }

    /// <summary>Opens another timeline at the same hour, or at its end if it is shorter.</summary>
    public void Open(Timeline timeline)
    {
        Require(timeline);
        if (timeline == Current) return;
        long tick = Math.Min(Tick, timeline.End);
        Current = timeline;
        Return(tick);
    }

    /// <summary>Starts a new timeline from the hour being watched, and opens it.</summary>
    public Timeline Branch(string? name = null)
    {
        var fork = Current.Fork(_nextId, Tidy(name) ?? $"Branch {_nextId}", Simulator);
        _nextId++;
        Revision++;
        _timelines.Add(fork);
        Current = fork;
        return fork;
    }

    /// <summary>Starts a new timeline from the scenario's first hour, with different luck.</summary>
    public Timeline StartOver(ulong seed)
    {
        var fresh = new Simulator(Scenario, seed);
        Simulator.Restore(fresh.Capture(), fresh.World.Events.All, []);
        Jumps++;
        Revision++;
        return Current = Begin($"Seed {seed}", seed);
    }

    /// <summary>
    /// Changes the world at the hour being watched. If that hour already has a recorded future, a new
    /// timeline is started first and returned, and the old one keeps its history.
    /// </summary>
    public Timeline? Intervene(string kind, string target, string field, long value)
    {
        var change = new Intervention(Tick, kind, target, field, value);
        if (Interventions.Problem(Simulator.World, change) is { } problem) throw new ArgumentException(problem);
        var branch = Rewound ? Branch() : null;
        Simulator.Intervene(change);
        Current.Log.Add(change);
        Revision++;
        Remember();
        return branch;
    }

    public void Rename(Timeline timeline, string name)
    {
        Require(timeline);
        if (Tidy(name) is not { } tidy || tidy == timeline.Name) return;
        timeline.Name = tidy;
        Revision++;
    }

    /// <summary>Deletes a timeline that is not open. Its branches keep their own copy of the past.</summary>
    public void Delete(Timeline timeline)
    {
        Require(timeline);
        if (timeline == Current) throw new ArgumentException("Open another timeline before deleting this one.");
        _timelines.Remove(timeline);
        Revision++;
    }

    /// <summary>A separate world at an hour of any timeline, for looking at two at once.</summary>
    public Simulator Visit(Timeline timeline, long tick)
    {
        Require(timeline);
        var sim = new Simulator(Scenario, timeline.Seed);
        Advance(sim, timeline, Math.Clamp(tick, 0, timeline.End));
        return sim;
    }

    private Timeline Begin(string name, ulong seed)
    {
        var timeline = new Timeline(_nextId++, name, seed, -1, 0);
        timeline.History.AddRange(Simulator.World.Events.All);
        timeline.Add(Simulator.Capture());
        _timelines.Add(timeline);
        return timeline;
    }

    private void Return(long tick)
    {
        Jumps++;
        Advance(Simulator, Current, tick);
    }

    private static void Advance(Simulator sim, Timeline timeline, long tick)
    {
        sim.Restore(timeline.Before(tick), timeline.History, timeline.Log);
        Repeat(sim, timeline);
        while (sim.World.Tick < tick)
        {
            sim.Step();
            Repeat(sim, timeline);
        }
    }

    private void ApplyRecorded() => Repeat(Simulator, Current);

    /// <summary>Applies the recorded interventions that belong to the hour just reached.</summary>
    private static void Repeat(Simulator sim, Timeline timeline)
    {
        for (int next = sim.InterventionLog.Count; next < timeline.Log.Count && timeline.Log[next].Tick == sim.World.Tick; next++)
        {
            sim.Intervene(timeline.Log[next]);
        }
    }

    private void Remember()
    {
        var events = Simulator.World.Events.All;
        for (int i = Current.History.Count; i < events.Count; i++) Current.History.Add(events[i]);
    }

    private void Require(Timeline timeline)
    {
        if (!_timelines.Contains(timeline)) throw new ArgumentException("That timeline is not part of this experiment.");
    }

    private static string? Tidy(string? name)
    {
        name = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return name.Length == 0 ? null : name.Length <= NameLimit ? name : name[..NameLimit];
    }
}
