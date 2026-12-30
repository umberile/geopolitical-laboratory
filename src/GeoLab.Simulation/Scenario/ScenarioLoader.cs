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
            s.Countries, s.Alliances, s.Wars, s.Regions, s.Connections, s.Equipment, s.Supplies, s.Templates, s.Headquarters, s.Formations, s.Aircraft, s.AirWings,
            s.Politics?.Relations ?? [], s.Politics?.Treaties ?? [], s.Politics?.Trade ?? [], s.Politics?.Sanctions ?? [], s.Politics?.Incidents ?? [], (s.Politics?.Treaties ?? []).SelectMany(t => t?.Members ?? []), (s.Politics?.Incidents ?? []).SelectMany(i => (i?.OnlyA ?? []).Concat(i?.OnlyB ?? [])),
            s.Countries.SelectMany(c => c?.Objectives ?? []), s.Alliances.SelectMany(a => a?.Members ?? []),
            s.Regions.SelectMany(r => r?.DepotSharedWith ?? []), s.Headquarters.SelectMany(h => h?.Sector ?? []), s.Headquarters.SelectMany(h => h?.Objectives ?? []), s.Sources, s.Regions.SelectMany(r => r?.Islands ?? []), s.Presentation.Backdrop.Land, s.Presentation.Backdrop.Rivers,
        ];
        if (lists.Any(l => l.Contains(null))) return ["A list in the scenario contains an empty (null) entry."];

        var countries = Ids(s.Countries.Select(c => c.Id), "country", problems);
        var regions = Ids(s.Regions.Select(r => r.Id), "region", problems);
        var equipment = Ids(s.Equipment.Select(e => e.Id), "equipment", problems);
        var supplies = Ids(s.Supplies.Select(x => x.Id), "supply", problems);
        var templates = Ids(s.Templates.Select(t => t.Id), "template", problems);
        var headquarters = Ids(s.Headquarters.Select(h => h.Id), "headquarters", problems);
        Ids(s.Formations.Select(f => f.Id), "formation", problems);
        var aircraft = Ids(s.Aircraft.Select(a => a.Id), "aircraft", problems);
        Ids(s.AirWings.Select(a => a.Id), "air wing", problems);
        Ids(s.Alliances.Select(a => a.Name), "alliance", problems);
        Check(s.Countries.Count > 0, "The scenario has no countries.");
        Check(s.Regions.Count > 0, "The scenario has no regions.");

        CheckRange(s.Equipment.Count, 0, 32, "The number of equipment kinds");
        CheckRange(s.Supplies.Count, 0, 8, "The number of supplies");
        // Factors multiply each other, so the limits keep the largest possible product in range.
        foreach (var e in s.Equipment)
        {
            CheckRange(e.Attack, 0, 10_000, $"equipment '{e.Id}' attack");
            CheckRange(e.Defense, 0, 10_000, $"equipment '{e.Id}' defense");
        }
        foreach (var x in s.Supplies)
        {
            CheckFraction(x.AttackWithout, $"supply '{x.Id}' attackWithout");
            CheckFraction(x.DefenseWithout, $"supply '{x.Id}' defenseWithout");
            CheckFraction(x.SpeedWithout, $"supply '{x.Id}' speedWithout");
            CheckRange(x.EnoughDays, 1, 100_000, $"supply '{x.Id}' enoughDays");
            CheckRange(x.DaysToAttack, 0, 100_000, $"supply '{x.Id}' daysToAttack");
            CheckRange(x.DaysToAbandon, 0, 100_000, $"supply '{x.Id}' daysToAbandon");
        }

        foreach (var c in s.Countries)
        {
            CheckFraction(c.WarSupport, $"country '{c.Id}' warSupport");
            CheckFraction(c.CasualtyTolerance, $"country '{c.Id}' casualtyTolerance");
            CheckFraction(c.Aggression, $"country '{c.Id}' aggression");
            CheckFraction(c.IntelligenceReliability, $"country '{c.Id}' intelligenceReliability");
            CheckFraction(c.AllianceCommitment, $"country '{c.Id}' allianceCommitment");
            CheckRange(c.AttackThreshold, 1000, 100_000, $"country '{c.Id}' attackThreshold");
            Check(IsColor(c.Color), $"country '{c.Id}' color '{c.Color}' is not #RRGGBB.");
            CheckRange(c.ManpowerStock, 0, 1_000_000_000, $"country '{c.Id}' manpowerStock");
            CheckRange(c.ManpowerPerDay, 0, 1_000_000_000, $"country '{c.Id}' manpowerPerDay");
            CheckFraction(c.Stability, $"country '{c.Id}' stability");
            CheckFraction(c.Mobilization, $"country '{c.Id}' mobilization");
            CheckFraction(c.NuclearRestraint, $"country '{c.Id}' nuclearRestraint");
            CheckRange(c.Economy, 0, 1_000_000_000, $"country '{c.Id}' economy");
            CheckRange(c.Population, 0, 10_000_000_000, $"country '{c.Id}' population");
            CheckRange(c.MobilizationDays, 1, 3650, $"country '{c.Id}' mobilizationDays");
            CheckRange(c.BattlefieldWeapons, 0, 100_000, $"country '{c.Id}' battlefieldWeapons");
            CheckRange(c.StrategicWeapons, 0, 100_000, $"country '{c.Id}' strategicWeapons");
            CheckRange(c.AircraftStock, 0, 1_000_000, $"country '{c.Id}' aircraftStock");
            CheckRange(c.AircraftPer100Days, 0, 1_000_000, $"country '{c.Id}' aircraftPer100Days");
            CheckAmounts(c.SupplyStock, supplies, 1_000_000_000, $"country '{c.Id}' supplyStock");
            CheckAmounts(c.SupplyPerDay, supplies, 1_000_000_000, $"country '{c.Id}' supplyPerDay");
            CheckAmounts(c.EquipmentStock, equipment, 1_000_000_000, $"country '{c.Id}' equipmentStock");
            CheckAmounts(c.EquipmentPer100Days, equipment, 1_000_000_000, $"country '{c.Id}' equipmentPer100Days");
            foreach (var o in c.Objectives)
            {
                Check(regions.Contains(o.Region), $"country '{c.Id}' has an objective in unknown region '{o.Region}'.");
                CheckFraction(o.Priority, $"country '{c.Id}' objective '{o.Region}' priority");
                CheckFraction(o.Claim, $"country '{c.Id}' objective '{o.Region}' claim");
            }
        }

        var look = s.Presentation;
        foreach (var (name, color) in new[] { ("water", look.Water), ("land", look.Land), ("ink", look.Ink), ("accent", look.Accent) })
        {
            Check(IsColor(color), $"presentation {name} '{color}' is not #RRGGBB.");
        }
        foreach (int[] land in look.Backdrop.Land) CheckOutline(land, 3, "A piece of backdrop land");
        foreach (int[] river in look.Backdrop.Rivers) CheckOutline(river, 2, "A backdrop river");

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
            CheckOutline(r.Polygon, 3, $"region '{r.Id}' polygon");
            foreach (int[] island in r.Islands) CheckOutline(island, 3, $"region '{r.Id}' island");
            Check(r.Center.Length == 2, $"region '{r.Id}' center must be x, y.");
            if (r.Center.Length == 2 && r.Polygon.Length >= 6)
            {
                Check(Within(r.Center[0], r.Polygon.Where((_, i) => i % 2 == 0)) && Within(r.Center[1], r.Polygon.Where((_, i) => i % 2 == 1)), $"region '{r.Id}' center lies outside its polygon.");
            }
            Check(Enum.IsDefined(r.Terrain), $"region '{r.Id}' has unknown terrain.");
            foreach (string guest in r.DepotSharedWith)
            {
                Check(countries.Contains(guest), $"region '{r.Id}' shares its depot with unknown country '{guest}'.");
                Check(guest == r.Owner || Allied(guest, r.Owner), $"region '{r.Id}' shares its depot with '{guest}', which is not an ally of '{r.Owner}'.");
            }
            CheckFraction(r.Infrastructure, $"region '{r.Id}' infrastructure");
            CheckFraction(r.Fortification, $"region '{r.Id}' fortification");
            CheckRange(r.DepotCapacity, 0, 1_000_000, $"region '{r.Id}' depotCapacity");
            CheckRange(r.Industry, 0, 1_000_000, $"region '{r.Id}' industry");
            CheckRange(r.Population, 0, 1_000_000_000, $"region '{r.Id}' population");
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
            CheckRange(t.AirDefense, 0, 1000, $"template '{t.Id}' airDefense");
            Check(t.Symbol.All(Enum.IsDefined), $"template '{t.Id}' has an unknown symbol mark.");
            CheckAmounts(t.Equipment, equipment, 100_000, $"template '{t.Id}' equipment");
            foreach (var (id, use) in t.Supplies)
            {
                Check(supplies.Contains(id), $"template '{t.Id}' uses unknown supply '{id}'.");
                if (use is null)
                {
                    problems.Add($"template '{t.Id}' supply '{id}' is empty (null).");
                    continue;
                }
                CheckRange(use.Idle, 0, 20_000, $"template '{t.Id}' supply '{id}' idle");
                CheckRange(use.Moving, 0, 20_000, $"template '{t.Id}' supply '{id}' moving");
                // Stocks are measured in days of combat, so a supply that is used at all is used in combat.
                CheckRange(use.Combat, 1, 20_000, $"template '{t.Id}' supply '{id}' combat");
            }
        }

        var commandOf = s.Headquarters.DistinctBy(h => h.Id).ToDictionary(h => h.Id, h => h.Country, StringComparer.Ordinal);
        var superiors = s.Headquarters.DistinctBy(h => h.Id).ToDictionary(h => h.Id, h => h.Superior, StringComparer.Ordinal);
        foreach (var h in s.Headquarters)
        {
            Check(countries.Contains(h.Country), $"headquarters '{h.Id}' has unknown country '{h.Country}'.");
            Check(h.Superior is null || headquarters.Contains(h.Superior), $"headquarters '{h.Id}' has unknown superior '{h.Superior}'.");
            Check(h.Superior is null || !commandOf.TryGetValue(h.Superior, out string? theirs) || theirs == h.Country || Allied(theirs, h.Country),
                $"headquarters '{h.Id}' is under '{h.Superior}', which belongs to neither its country nor an ally.");
            string? above = h.Superior;
            for (int level = 0; above is not null && level <= superiors.Count; level++)
            {
                if (level == superiors.Count || above == h.Id)
                {
                    problems.Add($"headquarters '{h.Id}' is under its own command.");
                    break;
                }
                above = superiors.GetValueOrDefault(above);
            }
            foreach (string r in h.Sector) Check(regions.Contains(r), $"headquarters '{h.Id}' covers unknown region '{r}'.");
            foreach (var o in h.Objectives)
            {
                Check(regions.Contains(o.Region), $"headquarters '{h.Id}' has an objective in unknown region '{o.Region}'.");
                CheckFraction(o.Priority, $"headquarters '{h.Id}' objective '{o.Region}' priority");
            }
            if (h.Aggression is { } bold) CheckFraction(bold, $"headquarters '{h.Id}' aggression");
            if (h.AttackThreshold is { } odds) CheckRange(odds, 1000, 100_000, $"headquarters '{h.Id}' attackThreshold");
        }
        var places = s.Regions.DistinctBy(r => r.Id).ToDictionary(r => r.Id, StringComparer.Ordinal);
        foreach (var f in s.Formations)
        {
            Check(countries.Contains(f.Country), $"formation '{f.Id}' has unknown country '{f.Country}'.");
            Check(regions.Contains(f.Region), $"formation '{f.Id}' starts in unknown region '{f.Region}'.");
            Check(f.Headquarters is null || commandOf.GetValueOrDefault(f.Headquarters) == f.Country,
                $"formation '{f.Id}' is under '{f.Headquarters}', which is not a headquarters of its country.");
            Check(templates.Contains(f.Template), $"formation '{f.Id}' has unknown template '{f.Template}'.");
            CheckRange(f.Strength, 1000, Fx.One, $"formation '{f.Id}' strength");
            CheckRange(f.PeacetimeManning, 1000, Fx.One, $"formation '{f.Id}' peacetimeManning");
            CheckFraction(f.Readiness, $"formation '{f.Id}' readiness");
            CheckFraction(f.Organization, $"formation '{f.Id}' organization");
            CheckFraction(f.Morale, $"formation '{f.Id}' morale");
            CheckFraction(f.Training, $"formation '{f.Id}' training");
            CheckFraction(f.Experience, $"formation '{f.Id}' experience");
            CheckFraction(f.Maintenance, $"formation '{f.Id}' maintenance");
            CheckFraction(f.Supply, $"formation '{f.Id}' supply");
            var region = places.GetValueOrDefault(f.Region);
            string? holder = region?.Controller ?? region?.Owner;
            Check(holder is null || holder == f.Country ||
                  s.Alliances.Any(a => a.Members.Contains(holder) && a.Members.Contains(f.Country)),
                $"formation '{f.Id}' starts in '{f.Region}', which neither its country nor an ally controls.");
        }

        foreach (var a in s.Aircraft)
        {
            CheckRange(a.AirCombat, 0, 10_000, $"aircraft '{a.Id}' airCombat");
            CheckRange(a.GroundAttack, 0, 10_000, $"aircraft '{a.Id}' groundAttack");
            CheckRange(a.RangeKm, 1, 40_000, $"aircraft '{a.Id}' rangeKm");
        }
        foreach (var a in s.AirWings)
        {
            Check(countries.Contains(a.Country), $"air wing '{a.Id}' has unknown country '{a.Country}'.");
            Check(aircraft.Contains(a.Aircraft), $"air wing '{a.Id}' has unknown aircraft '{a.Aircraft}'.");
            CheckRange(a.Count, 1, 10_000, $"air wing '{a.Id}' count");
            CheckFraction(a.Readiness, $"air wing '{a.Id}' readiness");
            CheckFraction(a.Training, $"air wing '{a.Id}' training");
            if (!places.TryGetValue(a.Region, out var home)) problems.Add($"air wing '{a.Id}' is based in unknown region '{a.Region}'.");
            else Check((home.Controller ?? home.Owner) == a.Country || Allied(home.Controller ?? home.Owner, a.Country), $"air wing '{a.Id}' is based in '{a.Region}', which neither its country nor an ally controls.");
        }

        if (s.Politics is { } p) ValidatePolitics();
        ValidateRules(s.Rules, CheckRange);
        return problems;

        void ValidatePolitics()
        {
            void Two(string a, string b, string what) => Check(countries.Contains(a) && countries.Contains(b) && a != b, $"{what} '{a}' and '{b}' does not name two known countries.");
            var pairs = new HashSet<(string, string)>();
            foreach (var r in p.Relations)
            {
                Two(r.A, r.B, "the relation between");
                Check(pairs.Add(string.CompareOrdinal(r.A, r.B) < 0 ? (r.A, r.B) : (r.B, r.A)), $"the relation between '{r.A}' and '{r.B}' is listed twice.");
                CheckFraction(r.Opinion, $"opinion between '{r.A}' and '{r.B}'");
                CheckFraction(r.Tension, $"tension between '{r.A}' and '{r.B}'");
                CheckRange(r.IncidentsPerDecade, 0, 3000, $"incidentsPerDecade between '{r.A}' and '{r.B}'");
            }
            foreach (var t in p.Treaties) foreach (string m in t.Members) Check(countries.Contains(m), $"treaty '{t.Name}' names unknown country '{m}'.");
            foreach (var t in p.Trade)
            {
                Two(t.From, t.To, "the trade between");
                CheckRange(t.Value, 0, 1_000_000_000, $"trade from '{t.From}' to '{t.To}'");
            }
            foreach (var x in p.Sanctions) Two(x.By, x.Against, "the sanctions between");
            foreach (var i in p.Incidents)
            {
                Check(i.Text.Contains("{a}", StringComparison.Ordinal) || i.Text.Contains("{b}", StringComparison.Ordinal), $"incident '{i.Text}' names neither {{a}} nor {{b}}.");
                CheckRange(i.Severity, -Fx.One, Fx.One, $"incident '{i.Text}' severity");
                CheckRange(i.Weight, 0, 10_000, $"incident '{i.Text}' weight");
                foreach (string c in i.OnlyA.Concat(i.OnlyB)) Check(countries.Contains(c), $"incident '{i.Text}' names unknown country '{c}'.");
            }
        }

        bool Allied(string a, string b) => s.Alliances.Any(x => x.Members.Contains(a) && x.Members.Contains(b));
        static bool Within(int value, IEnumerable<int> range) => value >= range.Min() && value <= range.Max();
        void CheckOutline(int[] pairs, int least, string what)
        {
            Check(pairs.Length >= least * 2 && pairs.Length % 2 == 0, $"{what} needs at least {(least == 2 ? "two" : "three")} x, y pairs.");
            Check(pairs.All(v => v is >= -1_000_000 and <= 1_000_000), $"{what} has coordinates beyond 1,000,000. One unit is meant to be about 100 m.");
        }
        void CheckFraction(int value, string what) => CheckRange(value, 0, Fx.One, what);
        void CheckAmounts(Dictionary<string, int> amounts, HashSet<string> known, long most, string what)
        {
            foreach (var (id, amount) in amounts)
            {
                Check(known.Contains(id), $"{what} names unknown '{id}'.");
                CheckRange(amount, 0, most, $"{what} '{id}'");
            }
        }
        void CheckRange(long value, long low, long high, string what) =>
            Check(value >= low && value <= high, $"{what} is {value}; expected {low} to {high}.");
    }

    private static void ValidateRules(RulesDef rules, Action<long, long, long, string> range)
    {
        foreach (var p in typeof(RulesDef).GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            // Factors multiply each other, so the limits keep the largest possible product in range.
            int most = p.Name is "PersonnelAttack" or "PersonnelDefense" ? 10_000 : p.Name is "DividedCommandPenalty" ? 3000 : p.Name is "StrikeLoss" or "StrikeDevastation" or "MobilizationCost" or "TensionDecay" or "MaxAirSupport" ? 10_000 : 100_000;
            if (p.GetValue(rules) is int value) range(value, p.Name is "StrikeDevastation" ? 1 : 0, most, $"rules.{Camel(p.Name)}");
            if (p.GetValue(rules) is int[] list)
            {
                range(list.Length, 6, 6, $"rules.{Camel(p.Name)} length");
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
