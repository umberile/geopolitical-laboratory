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
    /// <summary>Destruction by nuclear weapons, which lasts.</summary>
    public int Devastation { get; internal set; }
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

    // Politics and economy.
    public int Stability { get; internal set; } = def.Stability;
    /// <summary>Output compared with undisturbed peace.</summary>
    public int Economy { get; internal set; } = Fx.One;
    /// <summary>Share of the reservists who have been called up.</summary>
    public int Mobilization { get; internal set; } = def.Mobilization;
    public MobilizationGoal MobilizationGoal { get; internal set; } = def.Mobilization switch { 0 => MobilizationGoal.None, >= Fx.One => MobilizationGoal.Full, _ => MobilizationGoal.Partial };
    /// <summary>True while unrest at home is serious.</summary>
    public bool Unrest { get; internal set; }
    /// <summary>When the present government took over, or -1 if it is the first.</summary>
    public long GovernmentSince { get; internal set; } = -1;
    public NuclearStep NuclearStep { get; internal set; }
    public long NuclearTick { get; internal set; } = -1;
    public int NuclearEvent { get; internal set; } = -1;
    public int BattlefieldWeapons { get; internal set; } = def.BattlefieldWeapons;
    public int StrategicWeapons { get; internal set; } = def.StrategicWeapons;
    /// <summary>Destruction of the part of the country that lies off the map.</summary>
    public int HomelandDevastation { get; internal set; }
    public long CivilianDeaths { get; internal set; }
    public int AircraftStock { get; internal set; } = def.AircraftStock;
    internal int AircraftRemainder { get; set; }
    public long AircraftLost { get; internal set; }
    /// <summary>Share of the air power over its front that belongs to its own side.</summary>
    public int AirControl { get; internal set; } = 5000;
    public AirState AirState { get; internal set; }
    /// <summary>People living in its regions on the map.</summary>
    public long PeopleOnMap { get; internal set; }
    public long Population => Math.Max(PeopleOnMap, Def.Population);
    /// <summary>Share of the economy that depends on trade with each partner.</summary>
    public IReadOnlyList<(int Country, int Share)> Partners { get; internal set; } = [];

    // Totals.
    public long Casualties { get; internal set; }
    public long CasualtiesYesterday { get; internal set; }
    internal long CasualtiesAtLastReview { get; set; }
    internal long CasualtiesBeforeWar { get; set; }
    /// <summary>Lost since the country was last at peace.</summary>
    public long CasualtiesInWar => Casualties - CasualtiesBeforeWar;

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
    /// <summary>Reservists who have joined since mobilization began.</summary>
    public int CalledUp { get; internal set; }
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
    /// <summary>The people it should have when this share of the reservists is called up.</summary>
    public int Establishment(int mobilization) => (int)Fx.Mul(Template.Personnel, Fx.Lerp(Def.PeacetimeManning, Fx.One, mobilization));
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
    /// <summary>Power added by aircraft since the last round of missions.</summary>
    public long AttackSupport { get; internal set; }
    public long DefenseSupport { get; internal set; }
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
    public ImmutableArray<AirWing> Wings { get; init; } = [];
    /// <summary>Regions that can hold a depot, which never changes.</summary>
    internal ImmutableArray<Region> Depots { get; init; } = [];
    internal bool[,] AtWar { get; init; } = new bool[0, 0];
    internal bool[,] Allied { get; init; } = new bool[0, 0];
    /// <summary>Membership of each alliance, by alliance and country.</summary>
    internal bool[,] Member { get; init; } = new bool[0, 0];
    /// <summary>Former allies whose forces may stay in each other's countries until they fight.</summary>
    internal bool[,] Guests { get; init; } = new bool[0, 0];
    internal bool[,] Sanctioning { get; init; } = new bool[0, 0];
    /// <summary>What two countries think of each other, and how close they are to blows. Both are the same in either direction.</summary>
    internal int[,] Opinions { get; init; } = new int[0, 0];
    internal int[,] Tensions { get; init; } = new int[0, 0];
    /// <summary>The event that last raised the tension between two countries, or -1.</summary>
    internal int[,] TensionEvent { get; init; } = new int[0, 0];
    /// <summary>The hour until which an armistice binds two countries.</summary>
    internal long[,] TruceUntil { get; init; } = new long[0, 0];
    internal bool[] TreatyInForce { get; init; } = [];
    // Normal relations, fixed by the scenario.
    internal int[,] UsualOpinion { get; init; } = new int[0, 0];
    internal int[,] UsualTension { get; init; } = new int[0, 0];
    internal int[,] Friction { get; init; } = new int[0, 0];
    internal int[][] TreatyMembers { get; init; } = [];

    /// <summary>Hours since the scenario started.</summary>
    public long Tick { get; internal set; }
    public IReadOnlyList<Battle> Battles => Ongoing;
    internal List<Battle> Ongoing { get; } = [];
    public IReadOnlyList<War> Wars => OpenWars;
    internal List<War> OpenWars { get; } = [];
    public IReadOnlyList<Crisis> Crises => OpenCrises;
    internal List<Crisis> OpenCrises { get; } = [];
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
    /// <summary>True if forces of the first country may stand and march in the second.</summary>
    public bool Welcome(int a, int b) => a == b || (Allied[a, b] || Guests[a, b]) && !AtWar[a, b];

    public bool HasPolitics => Scenario.Politics is not null;
    public int Opinion(int a, int b) => Opinions[a, b];
    public int Tension(int a, int b) => Tensions[a, b];
    public bool Sanctions(int by, int against) => Sanctioning[by, against];
    public bool IsMember(int alliance, int country) => Member[alliance, country];
    public bool InTruce(int a, int b) => TruceUntil[a, b] > Tick;

    /// <summary>True if an alliance that promises mutual defence binds the two.</summary>
    public bool Sworn(int a, int b)
    {
        if (a == b) return false;
        for (int i = 0; i < Scenario.Alliances.Count; i++) if (Scenario.Alliances[i].MutualDefense && Member[i, a] && Member[i, b]) return true;
        return false;
    }

    /// <summary>Treaties in force that forbid these two to attack each other.</summary>
    public IEnumerable<int> Promises(int a, int b)
    {
        for (int i = 0; i < TreatyMembers.Length; i++)
        {
            if (TreatyInForce[i] && Scenario.Politics!.Treaties[i].NonAggression && TreatyMembers[i].Contains(a) && TreatyMembers[i].Contains(b)) yield return i;
        }
    }

    internal int[] BreakPromises(int a, int b)
    {
        int[] broken = [.. Promises(a, b)];
        foreach (int i in broken) TreatyInForce[i] = false;
        return broken;
    }

    /// <summary>Works out who is allied with whom from the alliances' present members.</summary>
    internal void UpdateAllies()
    {
        int n = Countries.Length;
        for (int a = 0; a < n; a++)
        {
            for (int b = 0; b < n; b++)
            {
                Allied[a, b] = false;
                for (int i = 0; i < Scenario.Alliances.Count && a != b; i++) Allied[a, b] |= Member[i, a] && Member[i, b];
            }
        }
    }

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
        return [country, .. Countries.Where(c => Sworn(country, c.Index)).Select(c => c.Index)];
    }

    /// <summary>Starts or ends a war between two countries and everyone bound to them.</summary>
    internal void SetWar(int a, int b, bool war)
    {
        if (war && !AtWar[a, b])
        {
            var begun = new War { Attacker = a, Defender = b, StartTick = Tick };
            begun.AttackerSide.AddRange([a, .. DrawnInto(a, b).Where(x => Sworn(x, a) && !Sworn(x, b))]);
            begun.DefenderSide.AddRange([b, .. DrawnInto(a, b).Where(x => Sworn(x, b) && !Sworn(x, a))]);
            OpenWars.Add(begun);
        }
        foreach (int x in Bloc(a))
        {
            foreach (int y in Bloc(b))
            {
                // Allies of each other stay at peace, whatever their other friends do.
                if (x != y && !Allied[x, y]) AtWar[x, y] = AtWar[y, x] = war;
            }
        }
        CloseWars();
    }

    /// <summary>Forgets wars in which nobody fights any more.</summary>
    internal void CloseWars() => OpenWars.RemoveAll(war => !war.AttackerSide.Exists(x => war.DefenderSide.Exists(y => AtWar[x, y])));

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

    public bool CanEnterFreely(int country, int region) => Welcome(country, Regions[region].Controller);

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
