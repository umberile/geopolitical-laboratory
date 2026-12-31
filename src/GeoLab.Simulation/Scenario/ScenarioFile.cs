using System.Text.Json.Serialization;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Scenario;

/// <summary>
/// The external, versioned scenario format. Everything about a particular era or theater lives
/// here. Fractions are basis points (10,000 = 100%), supplies are tons, positions are integers.
/// </summary>
public sealed record ScenarioFile
{
    public const int CurrentFormat = 3;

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
    /// <summary>Relations between countries. Without it nobody decides about war and peace, and a war lasts until someone outside ends it.</summary>
    public PoliticsDef? Politics { get; init; }
    public required List<RegionDef> Regions { get; init; }
    public required List<ConnectionDef> Connections { get; init; }
    /// <summary>The kinds of equipment that exist here: tanks, or spears, or anything else.</summary>
    public List<EquipmentDef> Equipment { get; init; } = [];
    /// <summary>What armies consume here: fuel, or grain, or anything else.</summary>
    public List<SupplyDef> Supplies { get; init; } = [];
    public required List<TemplateDef> Templates { get; init; }
    public List<HeadquartersDef> Headquarters { get; init; } = [];
    public required List<FormationDef> Formations { get; init; }
    /// <summary>The kinds of aircraft that exist here. None in most of history.</summary>
    public List<AircraftDef> Aircraft { get; init; } = [];
    public List<AirWingDef> AirWings { get; init; } = [];
    /// <summary>Where the data comes from, for the reader. Never read by the simulation.</summary>
    public List<string> Sources { get; init; } = [];
}

/// <summary>Scenario styling. Carried by the simulation but never read by it.</summary>
public sealed record PresentationDef
{
    public string Banner { get; init; } = "";
    // Colours of the program's first look. Files and saves from then still carry them. They have no effect.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Water { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Land { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Ink { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Accent { get; init; }
    public BackdropDef Backdrop { get; init; } = new();
}

/// <summary>What surrounds the theater on the map. Nothing can happen there.</summary>
public sealed record BackdropDef
{
    /// <summary>Outlines of land outside the theater, as x, y pairs.</summary>
    public List<int[]> Land { get; init; } = [];
    /// <summary>River courses, as x, y pairs.</summary>
    public List<int[]> Rivers { get; init; } = [];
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

    /// <summary>Tons by supply id. Anything not named is zero.</summary>
    public Dictionary<string, int> SupplyStock { get; init; } = [];
    public Dictionary<string, int> SupplyPerDay { get; init; } = [];
    public int ManpowerStock { get; init; }
    public int ManpowerPerDay { get; init; }
    /// <summary>Items in reserve by equipment id.</summary>
    public Dictionary<string, int> EquipmentStock { get; init; } = [];
    /// <summary>Replacement items delivered per 100 days, so slow production stays an integer.</summary>
    public Dictionary<string, int> EquipmentPer100Days { get; init; } = [];

    public List<ObjectiveDef> Objectives { get; init; } = [];

    // Politics. Only used when the scenario has a politics section.
    /// <summary>How secure the government is in normal times.</summary>
    public int Stability { get; init; } = 7000;
    /// <summary>Size of the economy, in the unit the scenario's trade uses.</summary>
    public int Economy { get; init; }
    /// <summary>All its people, including those living off the map. Zero means only those on the map.</summary>
    public long Population { get; init; }
    /// <summary>Days from the order until every reservist is with a formation.</summary>
    public int MobilizationDays { get; init; } = 14;
    /// <summary>How far reservists have been called up when the scenario begins.</summary>
    public int Mobilization { get; init; }
    /// <summary>Nuclear weapons for use against armies.</summary>
    public int BattlefieldWeapons { get; init; }
    /// <summary>Nuclear weapons that can reach the homeland of any enemy.</summary>
    public int StrategicWeapons { get; init; }
    /// <summary>How desperate a war must become before its leaders use nuclear weapons first.</summary>
    public int NuclearRestraint { get; init; } = 7000;

    /// <summary>Aircraft in reserve, and new ones per 100 days.</summary>
    public int AircraftStock { get; init; }
    public int AircraftPer100Days { get; init; }
}

public sealed record EquipmentDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Combat value of one item. For comparison, 100 people are worth 8 in attack and 20 in defence by default.</summary>
    public required int Attack { get; init; }
    public required int Defense { get; init; }
}

/// <summary>
/// Something armies consume, described by what happens without it. Days are days of combat use on
/// hand, in basis points of a day.
/// </summary>
public sealed record SupplyDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Share of its power a formation keeps in attack with none left.</summary>
    public int AttackWithout { get; init; } = 10_000;
    public int DefenseWithout { get; init; } = 10_000;
    /// <summary>Stocks below this begin to reduce fighting power.</summary>
    public int EnoughDays { get; init; } = 10_000;
    /// <summary>Share of its speed a formation keeps with none left.</summary>
    public int SpeedWithout { get; init; } = 10_000;
    /// <summary>Commands want this much on hand before they order an attack.</summary>
    public int DaysToAttack { get; init; } = 10_000;
    /// <summary>Attackers give up below this.</summary>
    public int DaysToAbandon { get; init; } = 1000;
}

public sealed record ObjectiveDef
{
    public required string Region { get; init; }
    /// <summary>How much the region matters once there is a war.</summary>
    public int Priority { get; init; } = 5000;
    /// <summary>How far the wish to have the region could be a reason to start a war.</summary>
    public int Claim { get; init; }
}

/// <summary>What stands between countries, and what binds them.</summary>
public sealed record PoliticsDef
{
    public List<RelationDef> Relations { get; init; } = [];
    public List<TreatyDef> Treaties { get; init; } = [];
    public List<TradeDef> Trade { get; init; } = [];
    public List<SanctionDef> Sanctions { get; init; } = [];
    /// <summary>What can go wrong between rivals. Without any, plain descriptions are used.</summary>
    public List<IncidentDef> Incidents { get; init; } = [];
}

/// <summary>Two countries that are not indifferent to each other. All others start with an opinion of 50% and no tension.</summary>
public sealed record RelationDef
{
    public required string A { get; init; }
    public required string B { get; init; }
    /// <summary>From hatred to friendship.</summary>
    public int Opinion { get; init; } = 5000;
    /// <summary>The level of tension that is normal between them. It returns there when nothing happens.</summary>
    public int Tension { get; init; }
    /// <summary>Incidents between them in ten years, at half tension.</summary>
    public int IncidentsPerDecade { get; init; }
}

public sealed record TreatyDef
{
    public required string Name { get; init; }
    public required List<string> Members { get; init; }
    /// <summary>Members have promised not to attack each other. Breaking the promise weighs against a war.</summary>
    public bool NonAggression { get; init; }
}

/// <summary>Exports from one country to another in a year, in the unit of the countries' economies.</summary>
public sealed record TradeDef
{
    public required string From { get; init; }
    public required string To { get; init; }
    /// <summary>In thousandths of the unit.</summary>
    public required int Value { get; init; }
}

public sealed record SanctionDef
{
    public required string By { get; init; }
    public required string Against { get; init; }
}

public sealed record IncidentDef
{
    /// <summary>One sentence without a full stop. {a} and {b} stand for the two countries.</summary>
    public required string Text { get; init; }
    /// <summary>Tension added, or taken away if negative.</summary>
    public int Severity { get; init; } = 600;
    /// <summary>How often it happens compared with the others.</summary>
    public int Weight { get; init; } = 10;
    /// <summary>The only countries that can be {a} or {b}. Empty means any rivals.</summary>
    public List<string> OnlyA { get; init; } = [];
    public List<string> OnlyB { get; init; } = [];
}

public sealed record AircraftDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>Value of one aircraft against other aircraft.</summary>
    public int AirCombat { get; init; }
    /// <summary>Value of one aircraft against ground forces, on the scale of equipment attack values.</summary>
    public int GroundAttack { get; init; }
    public required int RangeKm { get; init; }
}

public sealed record AirWingDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ShortName { get; init; }
    public required string Country { get; init; }
    public required string Aircraft { get; init; }
    /// <summary>Where it is based.</summary>
    public required string Region { get; init; }
    public required int Count { get; init; }
    public int Readiness { get; init; } = 7500;
    public int Training { get; init; } = 6000;
    public string Note { get; init; } = "";
}

public sealed record AllianceDef
{
    public required string Name { get; init; }
    public required List<string> Members { get; init; }
    /// <summary>When a war is declared on or by one member, all of them join it.</summary>
    public bool MutualDefense { get; init; }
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
    /// <summary>Allied countries whose own stocks may also be issued here, such as those of forces stationed abroad.</summary>
    public List<string> DepotSharedWith { get; init; } = [];
    public bool Capital { get; init; }
    /// <summary>Where names are drawn and roads meet, as x, y. One unit is meant to be about 100 m.</summary>
    public required int[] Center { get; init; }
    /// <summary>Boundary as x, y pairs in the same units. Neighbours must share identical vertices.</summary>
    public required int[] Polygon { get; init; }
    /// <summary>Outlines of islands that belong to the region. They are drawn, but nobody can stand on them.</summary>
    public List<int[]> Islands { get; init; } = [];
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
    /// <summary>Marks drawn on the map counter. Never read by the simulation.</summary>
    public List<SymbolMark> Symbol { get; init; } = [];
    public required int Personnel { get; init; }
    /// <summary>Items by equipment id.</summary>
    public Dictionary<string, int> Equipment { get; init; } = [];
    /// <summary>Consumption by supply id.</summary>
    public Dictionary<string, SupplyUseDef> Supplies { get; init; } = [];
    public int Quality { get; init; } = 10_000;
    public required int SpeedKmPerDay { get; init; }
    /// <summary>Danger to aircraft attacking near it.</summary>
    public int AirDefense { get; init; }
    /// <summary>Days of combat supply the formation carries itself.</summary>
    public int CarriedDays { get; init; } = 4;
}

/// <summary>Tons per day at full strength.</summary>
public sealed record SupplyUseDef
{
    public int Idle { get; init; }
    public int Moving { get; init; }
    public int Combat { get; init; }
}

/// <summary>A command between the nation and its formations.</summary>
public sealed record HeadquartersDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ShortName { get; init; }
    public required string Country { get; init; }
    /// <summary>The headquarters above it, which may belong to an ally.</summary>
    public string? Superior { get; init; }
    /// <summary>Regions it covers wherever its formations are.</summary>
    public List<string> Sector { get; init; } = [];
    /// <summary>Where it attacks if it can. Without any, it follows the national objective.</summary>
    public List<ObjectiveDef> Objectives { get; init; } = [];
    /// <summary>The commander's boldness. Defaults to the country's.</summary>
    public int? Aggression { get; init; }
    public int? AttackThreshold { get; init; }
}

public sealed record FormationDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ShortName { get; init; }
    public required string Country { get; init; }
    public required string Template { get; init; }
    /// <summary>The headquarters it answers to. Without one, national command directs it.</summary>
    public string? Headquarters { get; init; }
    public required string Region { get; init; }
    /// <summary>For the reader, such as which figures are estimates.</summary>
    public string Note { get; init; } = "";
    public int Strength { get; init; } = 10_000;
    /// <summary>Share of its people serving when the country is not mobilized. The rest are reservists.</summary>
    public int PeacetimeManning { get; init; } = 10_000;
    public int Readiness { get; init; } = 8500;
    public int Organization { get; init; } = 9000;
    public int Morale { get; init; } = 7500;
    public int Training { get; init; } = 6000;
    public int Experience { get; init; } = 1000;
    public int Maintenance { get; init; } = 7000;
    public int Supply { get; init; } = 10_000;
}
