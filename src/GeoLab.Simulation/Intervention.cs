using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation;

/// <summary>
/// One recorded change by the player. The same scenario, seed and interventions always replay to
/// the same world, so this record is the only way anything outside may alter a running simulation.
/// </summary>
/// <param name="Tick">The hour at which the change takes effect, before anything else happens.</param>
/// <param name="Kind">"formation", "country", "headquarters", "region", "wing", "relation" or "membership".</param>
/// <param name="Target">Entity id. For a relation, two country ids joined by a slash. For a membership, a country id, a slash and an alliance's name.</param>
/// <param name="Field">A name from <see cref="Interventions.FieldsOf"/>.</param>
public sealed record Intervention(long Tick, string Kind, string Target, string Field, long Value);

/// <summary>A property the player may change, with its legal range.</summary>
public sealed record EditableField(string Kind, string Name, string Label, long Min, long Max);

public static class Interventions
{
    private sealed record Access(EditableField Field, Func<World, string, long> Get, Action<World, string, long> Set);

    /// <summary>The fields every scenario has. Its supplies add one each for formations and countries.</summary>
    private static readonly List<Access> Common =
    [
        Of<Formation>("formation", "organization", "Organization", Fx.One, FindFormation, f => f.Organization, (f, v) => f.Organization = (int)v),
        Of<Formation>("formation", "morale", "Morale", Fx.One, FindFormation, f => f.Morale, (f, v) => f.Morale = (int)v),
        Of<Formation>("formation", "fatigue", "Fatigue", Fx.One, FindFormation, f => f.Fatigue, (f, v) => f.Fatigue = (int)v),
        Of<Formation>("formation", "readiness", "Readiness", Fx.One, FindFormation, f => f.Readiness, (f, v) => f.Readiness = (int)v),
        Of<Formation>("formation", "training", "Training", Fx.One, FindFormation, f => f.Training, (f, v) => f.Training = (int)v),
        Of<Country>("country", "warSupport", "War support", Fx.One, FindCountry, c => c.WarSupport, (c, v) => c.WarSupport = (int)v),
        Of<Country>("country", "casualtyTolerance", "Casualty tolerance", Fx.One, FindCountry, c => c.CasualtyTolerance, (c, v) => c.CasualtyTolerance = (int)v),
        Of<Country>("country", "aggression", "Aggression", Fx.One, FindCountry, c => c.Aggression, (c, v) => c.Aggression = (int)v),
        Of<Country>("country", "attackThreshold", "Odds wanted before attacking", 100_000, FindCountry, c => c.AttackThreshold, (c, v) => c.AttackThreshold = (int)v, 1000),
        Of<Country>("country", "intelligenceReliability", "Intelligence reliability", Fx.One, FindCountry, c => c.IntelligenceReliability, (c, v) => c.IntelligenceReliability = (int)v),
        Of<Country>("country", "allianceCommitment", "Alliance commitment", Fx.One, FindCountry, c => c.AllianceCommitment, (c, v) => c.AllianceCommitment = (int)v),
        Of<Command>("headquarters", "aggression", "Commander's aggression", Fx.One, FindCommand, h => h.Aggression, (h, v) => h.SetAggression((int)v)),
        Of<Command>("headquarters", "attackThreshold", "Odds wanted before attacking", 100_000, FindCommand, h => h.AttackThreshold, (h, v) => h.SetAttackThreshold((int)v), 1000),
        Of<Region>("region", "infrastructure", "Infrastructure", Fx.One, FindRegion, r => r.Infrastructure, (r, v) => r.Infrastructure = (int)v),
        Of<Region>("region", "fortification", "Fortification", Fx.One, FindRegion, r => r.Fortification, (r, v) => r.Fortification = (int)v),
        new(new EditableField("relation", "war", "At war", 0, 1), GetWar, SetWar),
    ];

    /// <summary>Fields that mean nothing unless the scenario has a politics section.</summary>
    private static readonly List<Access> Political =
    [
        Of<Country>("country", "stability", "Stability", Fx.One, FindCountry, c => c.Stability, (c, v) => c.Stability = (int)v),
        Of<Country>("country", "mobilization", "Reservists called up", Fx.One, FindCountry, c => c.Mobilization, (c, v) => c.Mobilization = (int)v),
        Of<Country>("country", "battlefieldWeapons", "Weapons against armies", 100_000, FindCountry, c => c.BattlefieldWeapons, (c, v) => c.BattlefieldWeapons = (int)v),
        Of<Country>("country", "strategicWeapons", "Strategic weapons", 100_000, FindCountry, c => c.StrategicWeapons, (c, v) => c.StrategicWeapons = (int)v),
        new(new EditableField("relation", "opinion", "Opinion of each other", 0, Fx.One), (w, t) => Between(w, t, w.Opinions), (w, t, v) => SetBetween(w, t, w.Opinions, v)),
        new(new EditableField("relation", "tension", "Tension", 0, Fx.One), (w, t) => Between(w, t, w.Tensions), (w, t, v) => SetBetween(w, t, w.Tensions, v)),
        new(new EditableField("relation", "sanctions", "Sanctions by the first on the second", 0, 1), (w, t) => w.Sanctioning[Pair(w, t).A, Pair(w, t).B] ? 1 : 0, (w, t, v) => w.Sanctioning[Pair(w, t).A, Pair(w, t).B] = v == 1),
        new(new EditableField("membership", "member", "Member", 0, 1), (w, t) => w.Member[Seat(w, t).Alliance, Seat(w, t).Country] ? 1 : 0, SetMember),
    ];

    private static readonly List<Access> Airborne =
    [
        Of<AirWing>("wing", "aircraft", "Aircraft", 100_000, FindWing, a => a.Aircraft, (a, v) => a.Aircraft = (int)v),
        Of<AirWing>("wing", "readiness", "Readiness", Fx.One, FindWing, a => a.Readiness, (a, v) => a.Readiness = (int)v),
    ];

    private const string SupplyPrefix = "supply:";

    /// <summary>Everything of this kind the player may change in this scenario, in the order to show it.</summary>
    public static IEnumerable<EditableField> FieldsOf(World w, string kind) => All(w).Where(a => a.Field.Kind == kind).Select(a => a.Field);

    private static IEnumerable<Access> All(World w)
    {
        foreach (var access in Common) yield return access;
        if (w.HasPolitics) foreach (var access in Political) yield return access;
        if (!w.Wings.IsEmpty) foreach (var access in Airborne) yield return access;
        for (int s = 0; s < w.Scenario.Supplies.Count; s++)
        {
            int i = s;
            var supply = w.Scenario.Supplies[i];
            yield return Of<Formation>("formation", SupplyPrefix + supply.Id, $"{supply.Name} (tons)", 1_000_000, FindFormation,
                f => f.Supplies[i] / 1000, (f, v) => f.Supplies[i] = Math.Min(v * 1000, f.Capacity(i)));
            yield return Of<Country>("country", SupplyPrefix + supply.Id, $"{supply.Name} stock (tons)", 1_000_000_000, FindCountry,
                c => c.Supplies[i] / 1000, (c, v) => c.Supplies[i] = v * 1000);
        }
    }

    public static long Read(World w, string kind, string target, string field) => Find(w, kind, field).Get(w, target);

    /// <summary>Explains what is wrong with an intervention, or returns null if it can be applied.</summary>
    public static string? Problem(World w, Intervention i)
    {
        var access = All(w).FirstOrDefault(a => a.Field.Kind == i.Kind && a.Field.Name == i.Field);
        if (access is null) return $"'{i.Kind}' has no editable field '{i.Field}'.";
        if (i.Value < access.Field.Min || i.Value > access.Field.Max)
        {
            return $"{access.Field.Label} must be between {access.Field.Min} and {access.Field.Max}, not {i.Value}.";
        }
        try
        {
            access.Get(w, i.Target);
            if (i.Kind == "relation" && i.Field == "war" && i.Value == 1)
            {
                var (a, b) = Pair(w, i.Target);
                if (w.Allied[a, b]) return $"'{i.Target}' are allies and cannot be put at war.";
            }
            if (i.Kind == "membership" && i.Value == 1)
            {
                var (alliance, country) = Seat(w, i.Target);
                var members = w.Countries.Where(c => w.Member[alliance, c.Index]).ToList();
                if (members.Find(m => w.AtWar[country, m.Index]) is { } enemy) return $"{w.Countries[country].Name} is at war with {enemy.Name}, a member.";
            }
            return null;
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    internal static void Apply(World w, Intervention i)
    {
        var access = Find(w, i.Kind, i.Field);
        long before = access.Get(w, i.Target);
        bool war = i is { Kind: "relation", Field: "war" };
        // Repeating what is already so must not draw in allies who chose to stay out.
        if (w.HasPolitics && war && before == i.Value) return;
        int[] others = war ? w.DrawnInto(Pair(w, i.Target).A, Pair(w, i.Target).B) : [];
        if (w.HasPolitics && war)
        {
            var (first, second) = (w.Bloc(Pair(w, i.Target).A), w.Bloc(Pair(w, i.Target).B));
            others = [.. others.Where(x => first.Contains(x) && second.Any(y => w.AtWar[x, y]) || second.Contains(x) && first.Any(y => w.AtWar[x, y]))];
        }
        access.Set(w, i.Target, i.Value);
        long after = access.Get(w, i.Target);
        string name = NameOf(w, i);
        var causes = new List<EventCause> { new("Player decision", "Changed from outside the simulation.", Fx.One) };
        // With politics, allies decide for themselves, and their decisions follow as events of their own.
        if (w.HasPolitics && war && i.Value == 1) return;
        int[] countries = i.Kind switch
        {
            "country" => [FindCountry(w, i.Target).Index],
            "headquarters" => [FindCommand(w, i.Target).Country],
            "relation" => [Pair(w, i.Target).A, Pair(w, i.Target).B],
            "membership" => [Seat(w, i.Target).Country],
            "wing" => [FindWing(w, i.Target).Country],
            _ => [],
        };
        if (others.Length > 0)
        {
            causes.Add(new("Mutual defence", $"Alliances bind {string.Join(", ", others.Select(o => w.Countries[o].Name))} to do the same.", 8000));
            countries = [.. countries, .. others];
        }
        w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.Intervention, Importance = 3,
            Headline = $"Intervention: {name}, {access.Field.Label.ToLowerInvariant()} changed",
            Countries = countries,
            Regions = i.Kind == "region" ? [FindRegion(w, i.Target).Index] : [],
            Formations = i.Kind == "formation" ? [FindFormation(w, i.Target).Index] : [],
            Causes = causes,
            Changes = [new(name, access.Field.Label, Show(access.Field, before), Show(access.Field, after))],
        });
    }

    private static string Show(EditableField field, long value) =>
        field.Max == 1 ? (value == 1 ? "Yes" : "No")
        : field.Max == Fx.One ? Fx.Percent((int)value)
        : field.Name == "attackThreshold" ? $"{Fx.Times((int)value)} to 1"
        : Fx.Number(value);

    private static string NameOf(World w, Intervention i) => i.Kind switch
    {
        "formation" => FindFormation(w, i.Target).Name,
        "country" => FindCountry(w, i.Target).Name,
        "headquarters" => FindCommand(w, i.Target).Name,
        "region" => FindRegion(w, i.Target).Name,
        "wing" => FindWing(w, i.Target).Name,
        "membership" => $"{w.Countries[Seat(w, i.Target).Country].Name} in {w.Scenario.Alliances[Seat(w, i.Target).Alliance].Name}",
        _ => $"{w.Countries[Pair(w, i.Target).A].Name} and {w.Countries[Pair(w, i.Target).B].Name}",
    };

    private static Access Find(World w, string kind, string field) =>
        All(w).FirstOrDefault(a => a.Field.Kind == kind && a.Field.Name == field) ?? throw new ArgumentException($"'{kind}' has no editable field '{field}'.");

    private static Access Of<T>(string kind, string name, string label, long max, Func<World, string, T> find,
        Func<T, long> get, Action<T, long> set, long min = 0) =>
        new(new EditableField(kind, name, label, min, max), (w, id) => get(find(w, id)), (w, id, v) => set(find(w, id), v));

    private static Formation FindFormation(World w, string id)
    {
        var f = w.Formations.FirstOrDefault(f => f.Def.Id == id) ?? throw new ArgumentException($"There is no formation '{id}'.");
        return !f.Destroyed ? f : throw new ArgumentException($"{f.Name} has been destroyed.");
    }

    private static Country FindCountry(World w, string id) =>
        w.Countries.FirstOrDefault(c => c.Def.Id == id) ?? throw new ArgumentException($"There is no country '{id}'.");

    private static Command FindCommand(World w, string id) =>
        w.Commands.FirstOrDefault(h => h.Def.Id == id) ?? throw new ArgumentException($"There is no headquarters '{id}'.");

    private static Region FindRegion(World w, string id) =>
        w.Regions.FirstOrDefault(r => r.Def.Id == id) ?? throw new ArgumentException($"There is no region '{id}'.");

    private static AirWing FindWing(World w, string id)
    {
        var a = w.Wings.FirstOrDefault(a => a.Def.Id == id) ?? throw new ArgumentException($"There is no air wing '{id}'.");
        return !a.Destroyed ? a : throw new ArgumentException($"{a.Name} no longer exists.");
    }

    private static (int Alliance, int Country) Seat(World w, string target)
    {
        int cut = target.IndexOf('/', StringComparison.Ordinal);
        int alliance = cut < 0 ? -1 : w.Scenario.Alliances.FindIndex(a => a.Name == target[(cut + 1)..]);
        return alliance >= 0 ? (alliance, FindCountry(w, target[..cut]).Index) : throw new ArgumentException($"'{target}' is not a country id and an alliance joined by '/'.");
    }

    private static void SetMember(World w, string target, long value)
    {
        var (alliance, country) = Seat(w, target);
        if (w.Member[alliance, country] == (value == 1)) return;
        if (value == 0)
        {
            Ai.Diplomacy.Leave(w, alliance, country, [new("Player decision", "Changed from outside the simulation.", Fx.One)]);
            return;
        }
        w.Member[alliance, country] = true;
        w.UpdateAllies();
        foreach (var o in w.Countries) if (w.Allied[country, o.Index]) w.Sanctioning[country, o.Index] = w.Sanctioning[o.Index, country] = false;
    }

    private static long Between(World w, string target, int[,] relation) => relation[Pair(w, target).A, Pair(w, target).B];

    private static void SetBetween(World w, string target, int[,] relation, long value)
    {
        var (a, b) = Pair(w, target);
        relation[a, b] = relation[b, a] = (int)value;
    }

    private static (int A, int B) Pair(World w, string target)
    {
        string[] ids = target.Split('/');
        if (ids.Length != 2 || ids[0] == ids[1]) throw new ArgumentException($"'{target}' is not two different country ids joined by '/'.");
        return (FindCountry(w, ids[0]).Index, FindCountry(w, ids[1]).Index);
    }

    private static long GetWar(World w, string target)
    {
        var (a, b) = Pair(w, target);
        return w.AtWar[a, b] ? 1 : 0;
    }

    private static void SetWar(World w, string target, long value)
    {
        var (a, b) = Pair(w, target);
        if (!w.HasPolitics) w.SetWar(a, b, value == 1);
        else if (value == 0)
        {
            Ai.Diplomacy.StopFighting(w, w.Bloc(a), w.Bloc(b));
            Ai.Diplomacy.SendHome(w, w.Bloc(a).Concat(w.Bloc(b)));
        }
        else if (!w.AtWar[a, b]) Ai.Diplomacy.StartWar(w, a, b, [new("Player decision", "Declared from outside the simulation.", Fx.One)], []);
    }
}
