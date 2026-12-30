using GeoLab.Simulation.Core;

namespace GeoLab.Simulation.Events;

public enum EventKind
{
    WarBegan,
    StanceChanged,
    ObjectiveChosen,
    AttackOrdered,
    BattleBegan,
    BattleWon,
    AttackAbandoned,
    FormationRetreated,
    FormationOverrun,
    FormationDestroyed,
    RegionCaptured,
    RegionLiberated,
    SupplyWorsened,
    SupplyRecovered,
    Intervention,
    Incident,
    CrisisBegan,
    CrisisEased,
    CrisisStep,
    Mobilization,
    Sanctions,
    AllianceDecision,
    PeaceMade,
    Unrest,
    GovernmentFell,
    NuclearThreat,
    NuclearStrike,
    AirControl,
    WingMoved,
    WingLost,
}

/// <summary>One contributing condition, strongest first within an event.</summary>
/// <param name="Factor">Short name, such as "Low organization".</param>
/// <param name="Detail">The measured value in words.</param>
/// <param name="Weight">Relative importance in basis points, used only for ordering and display.</param>
public sealed record EventCause(string Factor, string Detail, int Weight);

/// <summary>One piece of simulation state that the event changed.</summary>
public sealed record StateChange(string Entity, string Property, string From, string To);

/// <summary>A development in the simulation: what, when, who, why, and with what result.</summary>
public sealed record SimEvent
{
    public required int Id { get; init; }
    public required long Tick { get; init; }
    public required EventKind Kind { get; init; }
    /// <summary>1 is routine, 3 is major.</summary>
    public required int Importance { get; init; }
    public required string Headline { get; init; }
    public IReadOnlyList<int> Countries { get; init; } = [];
    public IReadOnlyList<int> Regions { get; init; } = [];
    public IReadOnlyList<int> Formations { get; init; } = [];
    public IReadOnlyList<EventCause> Causes { get; init; } = [];
    public IReadOnlyList<StateChange> Changes { get; init; } = [];
    /// <summary>Earlier events that led to this one.</summary>
    public IReadOnlyList<int> CausedBy { get; init; } = [];
}

/// <summary>Append-only record of everything notable, with a running hash for replay checks.</summary>
public sealed class EventLog
{
    private readonly List<SimEvent> _events = [];
    private StateHasher _hasher = new();

    public IReadOnlyList<SimEvent> All => _events;
    public ulong Hash => _hasher.Value;

    internal int Add(SimEvent e)
    {
        if (e.Id != _events.Count) throw new InvalidOperationException("Event ids must be sequential.");
        _events.Add(e);
        _hasher.Add(e.Tick);
        _hasher.Add((int)e.Kind);
        _hasher.Add(e.Headline);
        _hasher.Add(e.Countries);
        _hasher.Add(e.Regions);
        _hasher.Add(e.Formations);
        _hasher.Add(e.CausedBy);
        foreach (var c in e.Causes)
        {
            _hasher.Add(c.Factor);
            _hasher.Add(c.Detail);
            _hasher.Add(c.Weight);
        }
        foreach (var c in e.Changes)
        {
            _hasher.Add(c.Entity);
            _hasher.Add(c.Property);
            _hasher.Add(c.From);
            _hasher.Add(c.To);
        }
        return e.Id;
    }

    internal int NextId => _events.Count;

    /// <summary>Goes back to the first events of a recorded history.</summary>
    internal void Restore(IReadOnlyList<SimEvent> history, int count)
    {
        var kept = history.Take(count).ToList(); // The history may be this very log.
        _events.Clear();
        _hasher = new StateHasher();
        foreach (var e in kept) Add(e);
    }
}
