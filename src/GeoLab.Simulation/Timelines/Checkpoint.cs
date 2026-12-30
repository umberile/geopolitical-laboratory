namespace GeoLab.Simulation.Timelines;

/// <summary>
/// The state of a world as it reached one hour, before any intervention at that hour. The event
/// history and intervention log are kept by the timeline, so a checkpoint only counts them.
/// </summary>
public sealed class Checkpoint
{
    internal Checkpoint(long tick, ulong hash, int events, int interventions, byte[] state) =>
        (Tick, Hash, Events, Interventions, State) = (tick, hash, events, interventions, state);

    /// <summary>Bytes this checkpoint occupies, apart from the shared history.</summary>
    public int Size => State.Length;

    public long Tick { get; }
    /// <summary>The world's fingerprint, checked whenever the checkpoint is used.</summary>
    public ulong Hash { get; }
    public int Events { get; }
    public int Interventions { get; }
    internal byte[] State { get; }
}
