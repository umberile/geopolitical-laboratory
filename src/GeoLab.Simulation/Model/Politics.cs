using GeoLab.Simulation.Core;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Model;

/// <summary>A war between two countries and whoever joined them. It lasts until no two opponents are left fighting.</summary>
public sealed class War
{
    public required int Attacker { get; init; }
    public required int Defender { get; init; }
    public required long StartTick { get; init; }
    public int StartEvent { get; internal set; } = -1;
    /// <summary>Everyone who has fought on each side, the first country first.</summary>
    internal List<int> AttackerSide { get; } = [];
    internal List<int> DefenderSide { get; } = [];
    public IReadOnlyList<int> Attackers => AttackerSide;
    public IReadOnlyList<int> Defenders => DefenderSide;
}

/// <summary>A dispute that could end in war. Both leaderships choose each day how to act.</summary>
public sealed class Crisis
{
    public required int A { get; init; }
    public required int B { get; init; }
    public required long StartTick { get; init; }
    public int StartEvent { get; internal set; } = -1;
    /// <summary>The latest step either side took.</summary>
    public int LastEvent { get; internal set; } = -1;
    public Posture PostureA { get; internal set; }
    public Posture PostureB { get; internal set; }
}

/// <summary>A group of aircraft that lives at one base and flies one kind of mission at a time.</summary>
public sealed class AirWing(int index, AirWingDef def, AircraftDef type, int country, int region)
{
    public int Index { get; } = index;
    public AirWingDef Def { get; } = def;
    public AircraftDef Type { get; } = type;
    public string Name => Def.Name;
    public int Country { get; } = country;

    /// <summary>The region where it is based.</summary>
    public int Base { get; internal set; } = region;
    public int Aircraft { get; internal set; } = def.Count;
    /// <summary>Parts of an aircraft lost so far, in 1/10,000.</summary>
    internal int LossRemainder { get; set; }
    public int Readiness { get; internal set; } = def.Readiness;
    public AirMission Mission { get; internal set; }
    /// <summary>The region of its mission, or -1.</summary>
    public int Target { get; internal set; } = -1;
    public bool Destroyed { get; internal set; }

    /// <summary>Aircraft able to fly.</summary>
    public int Ready => (int)Fx.Mul(Aircraft, Readiness);
    internal int Skill => 7000 + Def.Training * 6 / 10;
}
