using GeoLab.Simulation.Events;

namespace GeoLab.Simulation.Timelines;

/// <summary>
/// One recorded history: a seed, the interventions, and everything that followed. It is complete in
/// itself, so the timeline it branched from can be deleted without affecting it.
/// </summary>
public sealed class Timeline
{
    /// <summary>More checkpoints than this and every second one is dropped.</summary>
    public const int CheckpointLimit = 128;

    internal readonly List<Intervention> Log = [];
    internal readonly List<SimEvent> History = [];
    internal readonly List<Checkpoint> Saved = [];

    internal Timeline(int id, string name, ulong seed, int parent, long branchTick) =>
        (Id, Name, Seed, Parent, BranchTick) = (id, name, seed, parent, branchTick);

    public int Id { get; }
    public string Name { get; internal set; }
    public ulong Seed { get; }
    /// <summary>The timeline this one branched from, or -1. That timeline may have been deleted.</summary>
    public int Parent { get; }
    /// <summary>The hour at which this timeline left its parent.</summary>
    public long BranchTick { get; }
    /// <summary>The last hour simulated so far.</summary>
    public long End { get; internal set; }
    /// <summary>Hours between checkpoints. Grows with the length of the history.</summary>
    public int Interval { get; internal set; } = 24;

    public IReadOnlyList<Intervention> Interventions => Log;
    public IReadOnlyList<SimEvent> Events => History;
    public IReadOnlyList<Checkpoint> Checkpoints => Saved;

    internal void Add(Checkpoint c)
    {
        Saved.Add(c);
        while (Saved.Count > CheckpointLimit)
        {
            Interval *= 2;
            Saved.RemoveAll(old => old.Tick % Interval != 0);
        }
    }

    internal Checkpoint Before(long tick)
    {
        int i = Saved.Count - 1;
        while (i > 0 && Saved[i].Tick > tick) i--;
        return Saved[i];
    }

    /// <summary>A new timeline sharing this one's past up to the present state of the simulator.</summary>
    internal Timeline Fork(int id, string name, Simulator present)
    {
        long now = present.World.Tick;
        var fork = new Timeline(id, name, Seed, Id, now) { End = now, Interval = Interval };
        fork.Log.AddRange(Log.Take(present.InterventionLog.Count));
        fork.History.AddRange(History.Take(present.World.Events.All.Count));
        fork.Saved.AddRange(Saved.Where(c => c.Tick <= now));
        return fork;
    }
}
