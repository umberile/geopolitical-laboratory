using System.Collections.Immutable;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Model;

/// <summary>Turns a validated scenario into starting world state.</summary>
public static class WorldBuilder
{
    public static World Build(ScenarioFile s, ulong seed)
    {
        var problems = ScenarioLoader.Validate(s);
        if (problems.Count > 0) throw new ScenarioException(problems);

        var countryIndex = Index(s.Countries.Select(c => c.Id));
        var regionIndex = Index(s.Regions.Select(r => r.Id));
        var templates = s.Templates.ToDictionary(t => t.Id, t => new UnitType(t, s), StringComparer.Ordinal);

        var countries = s.Countries.Select((c, i) => new Country(i, c, s)).ToArray();
        var regions = s.Regions.Select((r, i) => new Region(i, r)
        {
            Owner = countryIndex[r.Owner],
            Controller = countryIndex[r.Controller ?? r.Owner],
            DepotUsers = [.. r.DepotSharedWith.Prepend(r.Owner).Distinct().Select(c => countryIndex[c])],
        }).ToArray();
        var connections = s.Connections
            .Select((c, i) => new Connection(i, c, regionIndex[c.A], regionIndex[c.B])).ToArray();
        var links = connections.SelectMany(c => new[] { (From: c.A, Link: new Link(c.B, c.Index)), (From: c.B, Link: new Link(c.A, c.Index)) }).ToLookup(x => x.From, x => x.Link);
        foreach (var region in regions)
        {
            region.Links = [.. links[region.Index].OrderBy(l => l.Region)];
            countries[region.Owner].InitialIndustry += region.Def.Industry;
            countries[region.Owner].PeopleOnMap += region.Def.Population;
        }

        var commandIndex = Index(s.Headquarters.Select(h => h.Id));
        var commands = s.Headquarters.Select((h, i) => new Command(i, h, countries[countryIndex[h.Country]])
        {
            Superior = h.Superior is null ? -1 : commandIndex[h.Superior],
            Sector = h.Sector.Select(r => regionIndex[r]).ToArray(),
            Objectives = h.Objectives.OrderByDescending(o => o.Priority).Select(o => regionIndex[o.Region]).ToArray(),
        }).ToArray();
        var formations = s.Formations
            .Select((f, i) => new Formation(i, f, templates[f.Template], countryIndex[f.Country], regionIndex[f.Region])
            {
                Command = f.Headquarters is null ? -1 : commandIndex[f.Headquarters],
            })
            .ToArray();
        foreach (var f in formations)
        {
            // Without politics nobody is called up, so everyone serves from the start.
            int called = s.Politics is null ? Fx.One : countries[f.Country].Mobilization;
            f.Personnel = (int)Fx.Mul(f.Establishment(called), f.Def.Strength);
            f.CalledUp = f.Personnel - (int)Fx.Mul(f.Establishment(0), f.Def.Strength);
            for (int i = 0; i < f.Equipment.Count; i++) f.Equipment[i] = (int)Fx.Mul(f.Type.Equipment[i], f.Def.Strength);
            for (int i = 0; i < f.Supplies.Count; i++) f.Supplies[i] = Fx.Mul(f.Capacity(i), f.Def.Supply);
            countries[f.Country].InitialPersonnel += Fx.Mul(f.Template.Personnel, f.Def.Strength);
        }

        int n = countries.Length;
        var member = new bool[s.Alliances.Count, n];
        for (int i = 0; i < s.Alliances.Count; i++) foreach (string m in s.Alliances[i].Members) member[i, countryIndex[m]] = true;

        int[,] opinion = new int[n, n], tension = new int[n, n], friction = new int[n, n], events = new int[n, n];
        var sanctions = new bool[n, n];
        for (int a = 0; a < n; a++) for (int b = 0; b < n; b++) (opinion[a, b], events[a, b]) = (5000, -1);
        foreach (var r in s.Politics?.Relations ?? [])
        {
            int a = countryIndex[r.A], b = countryIndex[r.B];
            opinion[a, b] = opinion[b, a] = r.Opinion;
            tension[a, b] = tension[b, a] = r.Tension;
            friction[a, b] = friction[b, a] = r.IncidentsPerDecade;
        }
        foreach (var x in s.Politics?.Sanctions ?? []) sanctions[countryIndex[x.By], countryIndex[x.Against]] = true;
        foreach (var c in countries) c.Partners = Partners(s, c, countryIndex);

        var aircraft = s.Aircraft.ToDictionary(a => a.Id, StringComparer.Ordinal);
        var wings = s.AirWings.Select((a, i) => new AirWing(i, a, aircraft[a.Aircraft], countryIndex[a.Country], regionIndex[a.Region]));

        var world = new World
        {
            Scenario = s,
            Seed = seed,
            Countries = [.. countries],
            Regions = [.. regions],
            Depots = [.. regions.Where(r => r.Def.DepotCapacity > 0)],
            Connections = [.. connections],
            Formations = [.. formations],
            Commands = [.. commands],
            AtWar = new bool[n, n],
            Allied = new bool[n, n],
            Member = member,
            Guests = new bool[n, n],
            Sanctioning = sanctions,
            Opinions = (int[,])opinion.Clone(),
            Tensions = (int[,])tension.Clone(),
            TensionEvent = events,
            TruceUntil = new long[n, n],
            UsualOpinion = opinion,
            UsualTension = tension,
            Friction = friction,
            TreatyMembers = [.. (s.Politics?.Treaties ?? []).Select(t => t.Members.Select(m => countryIndex[m]).ToArray())],
            TreatyInForce = [.. (s.Politics?.Treaties ?? []).Select(_ => true)],
            Wings = [.. wings],
            LastControlEvent = Enumerable.Repeat(-1, regions.Length).ToArray(),
            LastControlTick = Enumerable.Repeat(-1L, regions.Length).ToArray(),
        };
        world.UpdateAllies();
        foreach (var war in s.Wars) world.SetWar(countryIndex[war.Attacker], countryIndex[war.Defender], true);
        for (int a = 0; a < s.Countries.Count; a++) for (int b = 0; b < a; b++) if (world.AtWar[a, b]) world.BreakPromises(a, b);
        return world;
    }

    /// <summary>
    /// How much of its economy a country owes to trade with each partner. Losing imports hurts as
    /// losing customers does, so it is the average of both flows.
    /// </summary>
    private static (int Country, int Share)[] Partners(ScenarioFile s, Country c, Dictionary<string, int> index)
    {
        if (s.Politics is null || c.Def.Economy == 0) return [];
        var flows = s.Politics.Trade.Where(t => t.From == c.Def.Id || t.To == c.Def.Id).GroupBy(t => index[t.From == c.Def.Id ? t.To : t.From]);
        return [.. flows.OrderBy(g => g.Key).Select(g => (g.Key, Math.Min(5000, Fx.Ratio(g.Sum(t => (long)t.Value) / 2, c.Def.Economy * 1000L))))];
    }

    private static Dictionary<string, int> Index(IEnumerable<string> ids) =>
        ids.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i, StringComparer.Ordinal);
}
