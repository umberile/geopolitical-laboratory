using System.Collections.Immutable;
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
    /// <summary>Countries whose stocks can be issued from a depot here, the owner included.</summary>
    internal ImmutableArray<int> DepotUsers { get; init; } = [];
    public ImmutableArray<Link> Links { get; internal set; } = [];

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

public sealed class Country(int index, CountryDef def, ScenarioFile s)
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

    // National stocks.
    /// <summary>Kilograms, in the order of the scenario's supply list.</summary>
    public Ledger<long> Supplies { get; } = new([.. UnitType.Resolve(def.SupplyStock, s.Supplies.Select(x => x.Id)).Select(t => t * 1000L)]);
    public int Manpower { get; internal set; } = def.ManpowerStock;
    /// <summary>In the order of the scenario's equipment list.</summary>
    public Ledger<int> EquipmentStock { get; } = new(UnitType.Resolve(def.EquipmentStock, s.Equipment.Select(e => e.Id)));
    /// <summary>Hundredths of an item carried over between days.</summary>
    internal int[] EquipmentRemainder { get; } = new int[s.Equipment.Count];
    internal int InitialIndustry { get; set; }
    internal long InitialPersonnel { get; set; }
    /// <summary>Daily production at full industry: tons of each supply, and hundredths of each kind of equipment.</summary>
    internal IReadOnlyList<int> SupplyOutput { get; } = UnitType.Resolve(def.SupplyPerDay, s.Supplies.Select(x => x.Id)).AsReadOnly();
    internal IReadOnlyList<int> EquipmentOutput { get; } = UnitType.Resolve(def.EquipmentPer100Days, s.Equipment.Select(e => e.Id)).AsReadOnly();

    // Decisions.
    public Stance Stance { get; internal set; } = Stance.AtPeace;
    public string StanceReason { get; internal set; } = "";
    public int StanceEvent { get; internal set; } = -1;
    public int ObjectiveEvent { get; internal set; } = -1;
    public int Objective { get; internal set; } = -1;
    public int PerceivedRatio { get; internal set; } = Fx.One;

    // What this country believes, which may be wrong.
    public Ledger<long> EnemyEstimate { get; } = new(s.Regions.Count);
    /// <summary>When each estimate was made, or -1 for regions that are not hostile.</summary>
    public Ledger<long> EstimateTick { get; } = Never(s.Regions.Count);
    /// <summary>When an attack on each region last failed, or -1. Commands grow wary of repeating it.</summary>
    public Ledger<long> SetbackTick { get; } = Never(s.Regions.Count);
    /// <summary>How well its own supply network reaches each region.</summary>
    public Ledger<int> SupplyReach { get; } = new(s.Regions.Count);

    // Totals.
    public long Casualties { get; internal set; }
    public long CasualtiesYesterday { get; internal set; }
    internal long CasualtiesAtLastReview { get; set; }

    private static Ledger<long> Never(int count)
    {
        var ledger = new Ledger<long>(count);
        ledger.Fill(-1);
        return ledger;
    }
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

public sealed class Formation(int index, FormationDef def, UnitType type, int country, int region)
{
    public int Index { get; } = index;
    public FormationDef Def { get; } = def;
    public UnitType Type { get; } = type;
    public TemplateDef Template => Type.Def;
    public int Country { get; } = country;
    /// <summary>The headquarters it answers to, or -1 for national command.</summary>
    public int Command { get; init; } = -1;
    public string Name => Def.Name;

    public int Location { get; internal set; } = region;
    /// <summary>Region being entered, or -1 when not on the road.</summary>
    public int NextRegion { get; internal set; } = -1;
    public int ProgressMeters { get; internal set; }
    public Order Order { get; } = new();
    public bool Destroyed { get; internal set; }
    public bool InBattle { get; internal set; }

    public int Personnel { get; internal set; }
    public Ledger<int> Equipment { get; } = new(type.Equipment.Count);
    public Ledger<int> Damaged { get; } = new(type.Equipment.Count);
    /// <summary>Fractional losses carried between hours, in 1/10,000 of an item. People come last.</summary>
    internal long[] LossRemainder { get; } = new long[type.Equipment.Count + 1];

    public int Organization { get; internal set; } = def.Organization;
    public int Morale { get; internal set; } = def.Morale;
    public int Fatigue { get; internal set; }
    public int Readiness { get; internal set; } = def.Readiness;
    public int Training { get; internal set; } = def.Training;
    public int Experience { get; internal set; } = def.Experience;
    public int Maintenance { get; internal set; } = def.Maintenance;
    public int Entrenchment { get; internal set; }

    /// <summary>Kilograms on hand, in the order of the scenario's supply list.</summary>
    public Ledger<long> Supplies { get; } = new(type.Combat.Length);
    public SupplyStatus Supply { get; internal set; } = SupplyStatus.Full;
    /// <summary>Share of requested tonnage that arrived in the last delivery.</summary>
    public int LastDelivery { get; internal set; } = Fx.One;
    public bool Connected { get; internal set; } = true;
    /// <summary>What limited the last delivery, in words. Empty when nothing did.</summary>
    public string SupplyConstraint { get; internal set; } = "";

    public bool Uses(int supply) => Type.Combat[supply] > 0;
    public long Capacity(int supply) => (long)Type.Combat[supply] * 1000 * Template.CarriedDays;
    /// <summary>Days of combat use on hand, in basis points of a day. Plenty when it does not use this supply.</summary>
    public int SupplyDays(int supply) => Uses(supply) ? Fx.Ratio(Supplies[supply], Type.Combat[supply] * 1000L) : Plenty;
    /// <summary>Days until the scarcest supply runs out in combat.</summary>
    public int ScarcestDays
    {
        get
        {
            int least = Plenty;
            for (int i = 0; i < Supplies.Count; i++) least = Math.Min(least, SupplyDays(i));
            return least;
        }
    }
    private const int Plenty = 1_000_000;
    public int Manning => Fx.Ratio(Personnel, Template.Personnel);
    public bool Retreating => Order.Kind == OrderKind.Retreat;
}

public sealed class Battle(int factors)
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
    /// <summary>Average combat modifiers in the last hour, in the order of <see cref="Systems.CombatModel.FactorName"/>.</summary>
    public IReadOnlyList<int> AttackFactors { get; internal set; } = [];
    public IReadOnlyList<int> DefenseFactors { get; internal set; } = [];
    /// <summary>Formations fighting now.</summary>
    public IReadOnlyList<int> Attackers { get; internal set; } = [];
    public IReadOnlyList<int> Defenders { get; internal set; } = [];
    /// <summary>Everyone who has taken part, in order of arrival.</summary>
    internal List<int> AllAttackers { get; } = [];
    internal List<int> AllDefenders { get; } = [];
    // Totals over every hour, so the result can be explained by the whole battle and not its last hour.
    internal long AttackPowerSum { get; set; }
    internal long DefensePowerSum { get; set; }
    internal long[] AttackFactorSum { get; } = new long[factors];
    internal long[] DefenseFactorSum { get; } = new long[factors];
    /// <summary>Retreats and losses that decided the battle.</summary>
    internal List<int> OutcomeEvents { get; } = [];
    /// <summary>Why attackers gave up, one entry per formation that did.</summary>
    internal List<EventCause> AttackerQuits { get; } = [];
}

/// <summary>The complete state of a running world. Systems mutate it; presentation only reads it.</summary>
public sealed class World
{
    public required ScenarioFile Scenario { get; init; }
    public ulong Seed { get; internal set; }
    public DeterministicRandom Random => new(Seed);
    public required ImmutableArray<Country> Countries { get; init; }
    public required ImmutableArray<Region> Regions { get; init; }
    public required ImmutableArray<Connection> Connections { get; init; }
    public required ImmutableArray<Formation> Formations { get; init; }
    public ImmutableArray<Command> Commands { get; init; } = [];
    /// <summary>Regions that can hold a depot, which never changes.</summary>
    internal ImmutableArray<Region> Depots { get; init; } = [];
    internal bool[,] AtWar { get; init; } = new bool[0, 0];
    internal bool[,] Allied { get; init; } = new bool[0, 0];

    /// <summary>Hours since the scenario started.</summary>
    public long Tick { get; internal set; }
    public IReadOnlyList<Battle> Battles => Ongoing;
    internal List<Battle> Ongoing { get; } = [];
    public EventLog Events { get; } = new();
    internal int NextBattleId { get; set; }
    /// <summary>The event that last changed control of each region, or -1.</summary>
    internal int[] LastControlEvent { get; init; } = [];
    /// <summary>When each region last changed hands, or -1.</summary>
    internal long[] LastControlTick { get; init; } = [];

    public RulesDef Rules => Scenario.Rules;
    public SimDate Now => Scenario.Start.AddHours(Tick);

    public bool Friendly(int a, int b) => a == b || Allied[a, b];
    public bool Hostile(int a, int b) => AtWar[a, b];

    /// <summary>True for the country itself, and for allies who are fighting one of its enemies.</summary>
    public bool FightsBeside(int country, int other)
    {
        if (country == other) return true;
        if (!Allied[country, other]) return false;
        for (int e = 0; e < Countries.Length; e++) if (AtWar[country, e] && AtWar[other, e]) return true;
        return false;
    }

    /// <summary>The country, and everyone bound to go to war and make peace together with it.</summary>
    public IReadOnlyList<int> Bloc(int country)
    {
        string id = Countries[country].Def.Id;
        var bound = Scenario.Alliances.Where(a => a.MutualDefense && a.Members.Contains(id)).SelectMany(a => a.Members).ToHashSet(StringComparer.Ordinal);
        return [country, .. Countries.Where(c => c.Index != country && bound.Contains(c.Def.Id)).Select(c => c.Index)];
    }

    /// <summary>Starts or ends a war between two countries and everyone bound to them.</summary>
    internal void SetWar(int a, int b, bool war)
    {
        foreach (int x in Bloc(a))
        {
            foreach (int y in Bloc(b))
            {
                // Allies of each other stay at peace, whatever their other friends do.
                if (x != y && !Allied[x, y]) AtWar[x, y] = AtWar[y, x] = war;
            }
        }
    }

    /// <summary>Everyone who starts or ends a war along with these two, because an alliance binds them.</summary>
    internal int[] DrawnInto(int a, int b)
    {
        var (first, second) = (Bloc(a), Bloc(b));
        bool Opposes(int x, IReadOnlyList<int> side) => side.Any(y => x != y && !Allied[x, y]);
        return [.. first.Where(x => Opposes(x, second)).Concat(second.Where(x => Opposes(x, first))).Distinct().Where(x => x != a && x != b).Order()];
    }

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
        foreach (var b in Ongoing) if (b.Region == region) return b;
        return null;
    }
}
