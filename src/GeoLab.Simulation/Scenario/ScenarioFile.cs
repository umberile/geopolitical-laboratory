using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Scenario;

/// <summary>
/// The external, versioned scenario format. Everything about a particular era or theater lives
/// here. Fractions are basis points (10,000 = 100%), supplies are tons, positions are integers.
/// </summary>
public sealed record ScenarioFile
{
    public const int CurrentFormat = 1;

    public required int FormatVersion { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    /// <summary>Any date from 9999 BC to AD 9999. Years before 1 are negative, and year 0 is 1 BC.</summary>
    public required SimDate Start { get; init; }
    public PresentationDef Presentation { get; init; } = new();
    public RulesDef Rules { get; init; } = new();
    public required List<CountryDef> Countries { get; init; }
    public List<AllianceDef> Alliances { get; init; } = [];
    public List<WarDef> Wars { get; init; } = [];
    public required List<RegionDef> Regions { get; init; }
    public required List<ConnectionDef> Connections { get; init; }
    public required List<TemplateDef> Templates { get; init; }
    public required List<FormationDef> Formations { get; init; }
}

/// <summary>Scenario styling. Carried by the simulation but never read by it.</summary>
public sealed record PresentationDef
{
    public string Banner { get; init; } = "";
    public string Water { get; init; } = "#0E151B";
    public string Land { get; init; } = "#2B343A";
    public string Ink { get; init; } = "#E4E0D2";
    public string Accent { get; init; } = "#E0A83C";
}

public sealed record CountryDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Code { get; init; }
    public string Color { get; init; } = "#808080";

    public int WarSupport { get; init; } = 7000;
    public int CasualtyTolerance { get; init; } = 5000;
    public int Aggression { get; init; } = 5000;
    /// <summary>Estimated force ratio the command wants before it attacks.</summary>
    public int AttackThreshold { get; init; } = 15_000;
    public int IntelligenceReliability { get; init; } = 6500;
    public int AllianceCommitment { get; init; } = 6000;

    public long FuelStock { get; init; }
    public long AmmoStock { get; init; }
    public long FuelPerDay { get; init; }
    public long AmmoPerDay { get; init; }
    public int ManpowerStock { get; init; }
    public int ManpowerPerDay { get; init; }
    public EquipmentDef EquipmentStock { get; init; } = new();
    /// <summary>Replacement items delivered per 100 days, so slow production stays an integer.</summary>
    public EquipmentDef EquipmentPer100Days { get; init; } = new();

    public List<ObjectiveDef> Objectives { get; init; } = [];
}

public sealed record EquipmentDef
{
    public int Tanks { get; init; }
    public int Carriers { get; init; }
    public int Artillery { get; init; }

    public int[] ToArray() => [Tanks, Carriers, Artillery];
}

public sealed record ObjectiveDef
{
    public required string Region { get; init; }
    public int Priority { get; init; } = 5000;
}

public sealed record AllianceDef
{
    public required string Name { get; init; }
    public required List<string> Members { get; init; }
}

public sealed record WarDef
{
    public required string Attacker { get; init; }
    public required string Defender { get; init; }
}

public sealed record RegionDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Owner { get; init; }
    /// <summary>Defaults to the owner.</summary>
    public string? Controller { get; init; }
    public Terrain Terrain { get; init; } = Terrain.Plains;
    public int Infrastructure { get; init; } = 7000;
    public int Fortification { get; init; }
    public int Population { get; init; }
    public int Industry { get; init; }
    /// <summary>Supply tonnage per day a depot here can issue. Zero means no depot.</summary>
    public int DepotCapacity { get; init; }
    public bool Capital { get; init; }
    public required int[] Center { get; init; }
    /// <summary>Boundary as x, y pairs. Neighbours must share identical vertices.</summary>
    public required int[] Polygon { get; init; }
}

public sealed record ConnectionDef
{
    public required string A { get; init; }
    public required string B { get; init; }
    public required int LengthKm { get; init; }
    /// <summary>Supply tonnage per day in either direction at full infrastructure.</summary>
    public required int Capacity { get; init; }
    public bool River { get; init; }
}

/// <summary>An organisation type shared by many formations.</summary>
public sealed record TemplateDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required FormationKind Kind { get; init; }
    public required int Personnel { get; init; }
    public required EquipmentDef Equipment { get; init; }
    public int Quality { get; init; } = 10_000;
    public required int SpeedKmPerDay { get; init; }
    public required int FuelIdle { get; init; }
    public required int FuelMoving { get; init; }
    public required int FuelCombat { get; init; }
    public required int AmmoCombat { get; init; }
    /// <summary>Days of combat supply the formation carries itself.</summary>
    public int CarriedDays { get; init; } = 4;
}

public sealed record FormationDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ShortName { get; init; }
    public required string Country { get; init; }
    public required string Template { get; init; }
    public required string Region { get; init; }
    public int Strength { get; init; } = 10_000;
    public int Readiness { get; init; } = 8500;
    public int Organization { get; init; } = 9000;
    public int Morale { get; init; } = 7500;
    public int Training { get; init; } = 6000;
    public int Experience { get; init; } = 1000;
    public int Maintenance { get; init; } = 7000;
    public int Supply { get; init; } = 10_000;
}
