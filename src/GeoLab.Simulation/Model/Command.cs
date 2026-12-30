using GeoLab.Simulation.Core;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Model;

/// <summary>
/// A headquarters below national command. It plans for its own formations and the ground around
/// them, with a commander of its own.
/// </summary>
public sealed class Command(int index, HeadquartersDef def, Country nation)
{
    public int Index { get; } = index;
    public HeadquartersDef Def { get; } = def;
    public string Name => Def.Name;
    public int Country { get; } = nation.Index;
    /// <summary>The headquarters above this one, which may belong to an ally, or -1.</summary>
    public int Superior { get; internal init; } = -1;
    /// <summary>Regions it is responsible for from the start.</summary>
    public IReadOnlyList<int> Sector { get; internal init; } = [];
    /// <summary>Its own objectives, the most important first.</summary>
    public IReadOnlyList<int> Objectives { get; internal init; } = [];

    /// <summary>How the commander differs from the nation's leaders, so a change of leaders is felt here too.</summary>
    internal int Boldness { get; set; } = (def.Aggression ?? nation.Def.Aggression) - nation.Def.Aggression;
    internal int Caution { get; set; } = (def.AttackThreshold ?? nation.Def.AttackThreshold) - nation.Def.AttackThreshold;

    public int Aggression => Fx.Clamp(nation.Aggression + Boldness);
    public int AttackThreshold => Math.Clamp(nation.AttackThreshold + Caution, 1000, 100_000);

    internal void SetAggression(int value) => Boldness = value - nation.Aggression;
    internal void SetAttackThreshold(int value) => Caution = value - nation.AttackThreshold;
}
