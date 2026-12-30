using System.Text.Json;
using System.Text.Json.Serialization;
using GeoLab.Simulation.Core;

namespace GeoLab.Simulation.Scenario;

public sealed class ScenarioException(IReadOnlyList<string> problems)
    : Exception("Invalid scenario:\n  " + string.Join("\n  ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

public static class ScenarioLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static ScenarioFile LoadFile(string path) => Parse(File.ReadAllText(path));

    public static ScenarioFile Parse(string json)
    {
        ScenarioFile? scenario;
        try
        {
            // Check the version first. A newer file would otherwise fail on its first unfamiliar field.
            using (var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new ScenarioException(["The file is not a scenario."]);
                if (root.TryGetProperty("formatVersion", out var version) && version.ValueKind == JsonValueKind.Number &&
                    version.TryGetInt32(out int number) && number != ScenarioFile.CurrentFormat)
                {
                    throw new ScenarioException([WrongFormat(number)]);
                }
            }
            scenario = JsonSerializer.Deserialize<ScenarioFile>(json, Options);
        }
        catch (JsonException e)
        {
            throw new ScenarioException([e.Message]);
        }
        if (scenario is null) throw new ScenarioException(["The file is empty."]);
        var problems = Validate(scenario);
        return problems.Count == 0 ? scenario : throw new ScenarioException(problems);
    }

    public static string Serialize(ScenarioFile scenario) => JsonSerializer.Serialize(scenario, Options);

    /// <summary>Returns every problem found, in words a scenario author can act on.</summary>
    public static List<string> Validate(ScenarioFile s)
    {
        var problems = new List<string>();
        void Check(bool ok, string message) { if (!ok) problems.Add(message); }

        if (s.FormatVersion != ScenarioFile.CurrentFormat)
        {
            return [WrongFormat(s.FormatVersion)];
        }

        IEnumerable<object?>[] lists =
        [
            s.Countries, s.Alliances, s.Wars, s.Regions, s.Connections, s.Templates, s.Formations,
            s.Countries.SelectMany(c => c?.Objectives ?? []), s.Alliances.SelectMany(a => a?.Members ?? []),
        ];
        if (lists.Any(l => l.Contains(null))) return ["A list in the scenario contains an empty (null) entry."];

        var countries = Ids(s.Countries.Select(c => c.Id), "country", problems);
        var regions = Ids(s.Regions.Select(r => r.Id), "region", problems);
        var templates = Ids(s.Templates.Select(t => t.Id), "template", problems);
        Ids(s.Formations.Select(f => f.Id), "formation", problems);
        Check(s.Countries.Count > 0, "The scenario has no countries.");
        Check(s.Regions.Count > 0, "The scenario has no regions.");

        foreach (var c in s.Countries)
        {
            CheckFraction(c.WarSupport, $"country '{c.Id}' warSupport");
            CheckFraction(c.CasualtyTolerance, $"country '{c.Id}' casualtyTolerance");
            CheckFraction(c.Aggression, $"country '{c.Id}' aggression");
            CheckFraction(c.IntelligenceReliability, $"country '{c.Id}' intelligenceReliability");
            CheckFraction(c.AllianceCommitment, $"country '{c.Id}' allianceCommitment");
            CheckRange(c.AttackThreshold, 1000, 100_000, $"country '{c.Id}' attackThreshold");
            Check(IsColor(c.Color), $"country '{c.Id}' color '{c.Color}' is not #RRGGBB.");
            long[] amounts =
            [
                c.FuelStock, c.AmmoStock, c.FuelPerDay, c.AmmoPerDay, c.ManpowerStock, c.ManpowerPerDay,
                .. c.EquipmentStock.ToArray(), .. c.EquipmentPer100Days.ToArray(),
            ];
            foreach (long amount in amounts) CheckRange(amount, 0, 1_000_000_000, $"country '{c.Id}' stocks and production");
            foreach (var o in c.Objectives)
            {
                Check(regions.Contains(o.Region), $"country '{c.Id}' has an objective in unknown region '{o.Region}'.");
                CheckFraction(o.Priority, $"country '{c.Id}' objective '{o.Region}' priority");
            }
        }

        foreach (var a in s.Alliances)
        {
            foreach (string m in a.Members)
            {
                Check(countries.Contains(m), $"alliance '{a.Name}' names unknown country '{m}'.");
            }
        }
        foreach (var w in s.Wars)
        {
            Check(countries.Contains(w.Attacker) && countries.Contains(w.Defender) && w.Attacker != w.Defender,
                $"war '{w.Attacker}' against '{w.Defender}' does not name two known countries.");
            Check(!s.Alliances.Any(a => a.Members.Contains(w.Attacker) && a.Members.Contains(w.Defender)),
                $"'{w.Attacker}' and '{w.Defender}' are both allied and at war.");
        }

        foreach (var r in s.Regions)
        {
            Check(countries.Contains(r.Owner), $"region '{r.Id}' has unknown owner '{r.Owner}'.");
            Check(r.Controller is null || countries.Contains(r.Controller), $"region '{r.Id}' has unknown controller '{r.Controller}'.");
            Check(r.Polygon.Length >= 6 && r.Polygon.Length % 2 == 0, $"region '{r.Id}' polygon needs at least three x, y pairs.");
            Check(r.Center.Length == 2, $"region '{r.Id}' center must be x, y.");
            Check(Enum.IsDefined(r.Terrain), $"region '{r.Id}' has unknown terrain.");
            CheckFraction(r.Infrastructure, $"region '{r.Id}' infrastructure");
            CheckFraction(r.Fortification, $"region '{r.Id}' fortification");
            CheckRange(r.DepotCapacity, 0, 1_000_000, $"region '{r.Id}' depotCapacity");
            CheckRange(r.Industry, 0, 1_000_000, $"region '{r.Id}' industry");
        }

        var seen = new HashSet<(string, string)>();
        foreach (var c in s.Connections)
        {
            bool known = regions.Contains(c.A) && regions.Contains(c.B) && c.A != c.B;
            Check(known, $"connection '{c.A}'-'{c.B}' does not join two known regions.");
            var key = string.CompareOrdinal(c.A, c.B) < 0 ? (c.A, c.B) : (c.B, c.A);
            Check(seen.Add(key), $"connection '{c.A}'-'{c.B}' is listed twice.");
            CheckRange(c.LengthKm, 1, 5000, $"connection '{c.A}'-'{c.B}' lengthKm");
            CheckRange(c.Capacity, 0, 1_000_000, $"connection '{c.A}'-'{c.B}' capacity");
        }

        foreach (var t in s.Templates)
        {
            CheckRange(t.Personnel, 1, 200_000, $"template '{t.Id}' personnel");
            CheckRange(t.SpeedKmPerDay, 1, 1000, $"template '{t.Id}' speedKmPerDay");
            CheckRange(t.Quality, 1, 100_000, $"template '{t.Id}' quality");
            CheckRange(t.CarriedDays, 2, 60, $"template '{t.Id}' carriedDays");
            CheckRange(t.FuelIdle, 0, 20_000, $"template '{t.Id}' fuelIdle");
            CheckRange(t.FuelMoving, 0, 20_000, $"template '{t.Id}' fuelMoving");
            CheckRange(t.FuelCombat, 1, 20_000, $"template '{t.Id}' fuelCombat");
            CheckRange(t.AmmoCombat, 1, 20_000, $"template '{t.Id}' ammoCombat");
            foreach (int n in t.Equipment.ToArray()) CheckRange(n, 0, 100_000, $"template '{t.Id}' equipment");
        }

        foreach (var f in s.Formations)
        {
            Check(countries.Contains(f.Country), $"formation '{f.Id}' has unknown country '{f.Country}'.");
            Check(regions.Contains(f.Region), $"formation '{f.Id}' starts in unknown region '{f.Region}'.");
            Check(templates.Contains(f.Template), $"formation '{f.Id}' has unknown template '{f.Template}'.");
            CheckRange(f.Strength, 1000, Fx.One, $"formation '{f.Id}' strength");
            CheckFraction(f.Readiness, $"formation '{f.Id}' readiness");
            CheckFraction(f.Organization, $"formation '{f.Id}' organization");
            CheckFraction(f.Morale, $"formation '{f.Id}' morale");
            CheckFraction(f.Training, $"formation '{f.Id}' training");
            CheckFraction(f.Experience, $"formation '{f.Id}' experience");
            CheckFraction(f.Maintenance, $"formation '{f.Id}' maintenance");
            CheckFraction(f.Supply, $"formation '{f.Id}' supply");
            var region = s.Regions.FirstOrDefault(r => r.Id == f.Region);
            string? holder = region?.Controller ?? region?.Owner;
            Check(holder is null || holder == f.Country ||
                  s.Alliances.Any(a => a.Members.Contains(holder) && a.Members.Contains(f.Country)),
                $"formation '{f.Id}' starts in '{f.Region}', which neither its country nor an ally controls.");
        }

        ValidateRules(s.Rules, CheckRange);
        return problems;

        void CheckFraction(int value, string what) => CheckRange(value, 0, Fx.One, what);
        void CheckRange(long value, long low, long high, string what) =>
            Check(value >= low && value <= high, $"{what} is {value}; expected {low} to {high}.");
    }

    private static void ValidateRules(RulesDef rules, Action<long, long, long, string> range)
    {
        foreach (var p in typeof(RulesDef).GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            // Factors multiply each other, so the limits keep the largest possible product in range.
            int most = p.Name is "EquipmentAttack" or "EquipmentDefense" or "PersonnelAttack" or "PersonnelDefense" ? 10_000 : 100_000;
            if (p.GetValue(rules) is int value) range(value, 0, most, $"rules.{Camel(p.Name)}");
            if (p.GetValue(rules) is int[] list)
            {
                int expected = p.Name.StartsWith("Terrain", StringComparison.Ordinal) ? 6 : 3;
                range(list.Length, expected, expected, $"rules.{Camel(p.Name)} length");
                foreach (int v in list) range(v, 1, most, $"rules.{Camel(p.Name)} entries");
            }
        }
    }

    private static string WrongFormat(int version) => $"formatVersion is {version}; this build reads {ScenarioFile.CurrentFormat}.";

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static HashSet<string> Ids(IEnumerable<string> ids, string what, List<string> problems)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            if (!set.Add(id)) problems.Add($"{what} id '{id}' is used twice.");
        }
        return set;
    }

    private static bool IsColor(string text) =>
        text.Length == 7 && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit);
}
