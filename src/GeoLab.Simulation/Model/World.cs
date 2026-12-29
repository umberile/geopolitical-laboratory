using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Model;

public readonly record struct Link(int Region, int Connection);

public sealed class Region(int index, RegionDef def)
{
    public int Index { get; } = index;
    public RegionDef Def { get; } = def;
    public string Name => Def.Name;
    public int Owner { get; init; }
    public Link[] Links { get; internal set; } = [];

    public int Controller { get; internal set; }
    public int Infrastructure { get; internal set; } = def.Infrastructure;
    public int Fortification { get; internal set; } = def.Fortification;
}

public sealed class Connection(int index, ConnectionDef def, int a, int b)
{
    public int Index { get; } = index;
    public ConnectionDef Def { get; } = def;
    public int A { get; } = a;
    public int B { get; } = b;
}

public sealed class Country(int index, CountryDef def, int regionCount)
{
    public int Index { get; } = index;
    public CountryDef Def { get; } = def;
    public string Name => Def.Name;

    // Leadership and doctrine. Editable while running.
    public int WarSupport { get; internal set; } = def.WarSupport;
    public int CasualtyTolerance { get; internal set; } = def.CasualtyTolerance;
    public int Aggression { get; internal set; } = def.Aggression;
    public int AttackThreshold { get; internal set; } = def.AttackThreshold;
    public int IntelligenceReliability { get; internal set; } = def.IntelligenceReliability;
    public int AllianceCommitment { get; internal set; } = def.AllianceCommitment;

    // National stocks. Fuel and ammunition are kilograms.
    public long Fuel { get; internal set; } = def.FuelStock * 1000;
    public long Ammo { get; internal set; } = def.AmmoStock * 1000;
    public int Manpower { get; internal set; } = def.ManpowerStock;
    public int[] EquipmentStock { get; } = def.EquipmentStock.ToArray();
    /// <summary>Hundredths of an item carried over between days.</summary>
    internal int[] EquipmentRemainder { get; } = new int[3];
    internal int InitialIndustry { get; set; }
    internal int InitialRegions { get; set; }
    internal long InitialPersonnel { get; set; }

    // Decisions.
    public Stance Stance { get; internal set; } = Stance.AtPeace;
    public string StanceReason { get; internal set; } = "";
    public int StanceEvent { get; internal set; } = -1;
    public int ObjectiveEvent { get; internal set; } = -1;
    public int Objective { get; internal set; } = -1;
    public int PerceivedRatio { get; internal set; } = Fx.One;

    // What this country believes, which may be wrong.
    public long[] EnemyEstimate { get; } = new long[regionCount];
    public long[] EstimateTick { get; } = new long[regionCount];
    /// <summary>How well its own supply network reaches each region.</summary>
    public int[] SupplyReach { get; } = new int[regionCount];

    // Totals.
    public long Casualties { get; internal set; }
    public long CasualtiesYesterday { get; internal set; }
    internal long CasualtiesAtLastReview { get; set; }
}

public sealed class Order
{
    public OrderKind Kind { get; internal set; } = OrderKind.Hold;
    public int Target { get; internal set; } = -1;
    public long IssuedTick { get; internal set; }
    public string Reason { get; internal set; } = "Holding its starting position.";
    /// <summary>The event that explains this order, or -1.</summary>
    public int EventId { get; internal set; } = -1;
}

public sealed class Formation(int index, FormationDef def, TemplateDef template, int country, int region)
{
    public int Index { get; } = index;
    public FormationDef Def { get; } = def;
    public TemplateDef Template { get; } = template;
    public int Country { get; } = country;
    public string Name => Def.Name;

    public int Location { get; internal set; } = region;
    /// <summary>Region being entered, or -1 when not on the road.</summary>
    public int NextRegion { get; internal set; } = -1;
    public int ProgressMeters { get; internal set; }
    public Order Order { get; } = new();
    public bool Destroyed { get; internal set; }
    public bool InBattle { get; internal set; }

    public int Personnel { get; internal set; }
    public int[] Equipment { get; } = new int[3];
    public int[] Damaged { get; } = new int[3];
    /// <summary>Fractional losses carried between hours, in 1/10,000 of an item or person.</summary>
    internal long[] LossRemainder { get; } = new long[4];

    public int Organization { get; internal set; } = def.Organization;
    public int Morale { get; internal set; } = def.Morale;
    public int Fatigue { get; internal set; }
    public int Readiness { get; internal set; } = def.Readiness;
    public int Training { get; internal set; } = def.Training;
    public int Experience { get; internal set; } = def.Experience;
    public int Maintenance { get; internal set; } = def.Maintenance;
    public int Entrenchment { get; internal set; }

    public long Fuel { get; internal set; }
    public long Ammo { get; internal set; }
    public SupplyStatus Supply { get; internal set; } = SupplyStatus.Full;
    /// <summary>Share of requested tonnage that arrived in the last delivery.</summary>
    public int LastDelivery { get; internal set; } = Fx.One;
    public bool Connected { get; internal set; } = true;
    /// <summary>What limited the last delivery, in words. Empty when nothing did.</summary>
    public string SupplyConstraint { get; internal set; } = "";

    public long FuelCapacity => (long)Template.FuelCombat * 1000 * Template.CarriedDays;
    public long AmmoCapacity => (long)Template.AmmoCombat * 1000 * Template.CarriedDays;
    /// <summary>Days of combat fuel on hand, in basis points of a day.</summary>
    public int FuelDays => Fx.Ratio(Fuel, Template.FuelCombat * 1000L);
    public int AmmoDays => Fx.Ratio(Ammo, Template.AmmoCombat * 1000L);
    public int Manning => Fx.Ratio(Personnel, Template.Personnel);
    public bool Retreating => Order.Kind == OrderKind.Retreat;
}

public sealed class Battle
{
    public required int Id { get; init; }
    public required int Region { get; init; }
    public required long StartTick { get; init; }
    public int StartEvent { get; internal set; } = -1;
    public int Hours { get; internal set; }
    public int UnfavorableHours { get; internal set; }
    /// <summary>The defence has collapsed and the attackers are moving in.</summary>
    public bool Breakthrough { get; internal set; }
    /// <summary>Attacking power over defending power in the last hour.</summary>
    public int Ratio { get; internal set; }
    public long AttackPower { get; internal set; }
    public long DefensePower { get; internal set; }
    public int AttackerLosses { get; internal set; }
    public int DefenderLosses { get; internal set; }
    /// <summary>Average combat modifiers in the last hour, indexed by <see cref="Systems.CombatFactor"/>.</summary>
    public int[] AttackFactors { get; internal set; } = [];
    public int[] DefenseFactors { get; internal set; } = [];
    public List<int> Attackers { get; } = [];
    public List<int> Defenders { get; } = [];
    /// <summary>Retreats and losses that decided the battle.</summary>
    internal List<int> OutcomeEvents { get; } = [];
    /// <summary>Why attackers gave up, one entry per formation that did.</summary>
    internal List<EventCause> AttackerQuits { get; } = [];
    internal int LastAttackerCountry { get; set; } = -1;
}

/// <summary>The complete state of a running world. Systems mutate it; presentation only reads it.</summary>
public sealed class World
{
    public required ScenarioFile Scenario { get; init; }
    public required ulong Seed { get; init; }
    public required DeterministicRandom Random { get; init; }
    public required Country[] Countries { get; init; }
    public required Region[] Regions { get; init; }
    public required Connection[] Connections { get; init; }
    public required Formation[] Formations { get; init; }
    public required bool[,] AtWar { get; init; }
    public required bool[,] Allied { get; init; }

    /// <summary>Hours since the scenario started.</summary>
    public long Tick { get; internal set; }
    public List<Battle> Battles { get; } = [];
    public EventLog Events { get; } = new();
    internal int NextBattleId { get; set; }
    /// <summary>The event that last changed control of each region, or -1.</summary>
    internal int[] LastControlEvent { get; init; } = [];

    public RulesDef Rules => Scenario.Rules;
    public DateTime Now => Scenario.Start.AddHours(Tick);

    public bool Friendly(int a, int b) => a == b || Allied[a, b];
    public bool Hostile(int a, int b) => AtWar[a, b];

    public bool IsAtWar(int country)
    {
        for (int i = 0; i < Countries.Length; i++) if (AtWar[country, i]) return true;
        return false;
    }

    public bool CanEnterFreely(int country, int region) => Friendly(country, Regions[region].Controller);

    public Connection? ConnectionBetween(int a, int b)
    {
        foreach (var link in Regions[a].Links) if (link.Region == b) return Connections[link.Connection];
        return null;
    }

    public IEnumerable<Formation> FormationsIn(int region)
    {
        foreach (var f in Formations) if (!f.Destroyed && f.Location == region) yield return f;
    }

    /// <summary>True if a hostile formation in the region is able to contest it.</summary>
    public bool IsContestedAgainst(int region, int country)
    {
        foreach (var f in Formations)
        {
            if (!f.Destroyed && f.Location == region && !f.Retreating && Hostile(f.Country, country)) return true;
        }
        return false;
    }

    /// <summary>True if any neighbouring region is controlled by a country at war with this one.</summary>
    public bool IsFrontFor(int region, int country)
    {
        foreach (var link in Regions[region].Links)
        {
            if (Hostile(country, Regions[link.Region].Controller)) return true;
        }
        return false;
    }

    public Battle? BattleIn(int region)
    {
        foreach (var b in Battles) if (b.Region == region) return b;
        return null;
    }
}
