using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation;

/// <summary>
/// One recorded change by the player. The same scenario, seed and interventions always replay to
/// the same world, so this record is the only way anything outside may alter a running simulation.
/// </summary>
/// <param name="Tick">The hour at which the change takes effect, before anything else happens.</param>
/// <param name="Kind">"formation", "country", "headquarters", "region" or "relation".</param>
/// <param name="Target">Entity id. For a relation, two country ids joined by a slash.</param>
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

    private const string SupplyPrefix = "supply:";

    /// <summary>Everything of this kind the player may change in this scenario, in the order to show it.</summary>
    public static IEnumerable<EditableField> FieldsOf(World w, string kind) => All(w).Where(a => a.Field.Kind == kind).Select(a => a.Field);

    private static IEnumerable<Access> All(World w)
    {
        foreach (var access in Common) yield return access;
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
            if (i.Kind == "relation" && i.Value == 1)
            {
                var (a, b) = Pair(w, i.Target);
                if (w.Allied[a, b]) return $"'{i.Target}' are allies and cannot be put at war.";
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
        access.Set(w, i.Target, i.Value);
        long after = access.Get(w, i.Target);
        string name = NameOf(w, i);
        var causes = new List<EventCause> { new("Player decision", "Changed from outside the simulation.", Fx.One) };
        int[] countries = i.Kind switch
        {
            "country" => [FindCountry(w, i.Target).Index],
            "headquarters" => [FindCommand(w, i.Target).Country],
            "relation" => [Pair(w, i.Target).A, Pair(w, i.Target).B],
            _ => [],
        };
        if (i.Kind == "relation")
        {
            var (a, b) = Pair(w, i.Target);
            int[] others = [.. w.Bloc(a).Concat(w.Bloc(b)).Except(countries).Order()];
            if (others.Length > 0)
            {
                causes.Add(new("Mutual defence", $"Alliances bind {string.Join(", ", others.Select(o => w.Countries[o].Name))} to do the same.", 8000));
                countries = [.. countries, .. others];
            }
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
        field.Kind == "relation" ? (value == 1 ? "Yes" : "No")
        : field.Max == Fx.One ? Fx.Percent((int)value)
        : field.Name == "attackThreshold" ? $"{Fx.Times((int)value)} to 1"
        : Fx.Number(value);

    private static string NameOf(World w, Intervention i) => i.Kind switch
    {
        "formation" => FindFormation(w, i.Target).Name,
        "country" => FindCountry(w, i.Target).Name,
        "headquarters" => FindCommand(w, i.Target).Name,
        "region" => FindRegion(w, i.Target).Name,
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
        w.SetWar(a, b, value == 1);
    }
}
