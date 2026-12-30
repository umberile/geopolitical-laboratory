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
            f.Personnel = (int)Fx.Mul(f.Template.Personnel, f.Def.Strength);
            for (int i = 0; i < f.Equipment.Count; i++) f.Equipment[i] = (int)Fx.Mul(f.Type.Equipment[i], f.Def.Strength);
            for (int i = 0; i < f.Supplies.Count; i++) f.Supplies[i] = Fx.Mul(f.Capacity(i), f.Def.Supply);
            countries[f.Country].InitialPersonnel += f.Personnel;
        }

        int n = countries.Length;
        var allied = new bool[n, n];
        foreach (var alliance in s.Alliances)
        {
            foreach (string a in alliance.Members)
            {
                foreach (string b in alliance.Members)
                {
                    if (a != b) allied[countryIndex[a], countryIndex[b]] = true;
                }
            }
        }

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
            Allied = allied,
            LastControlEvent = Enumerable.Repeat(-1, regions.Length).ToArray(),
            LastControlTick = Enumerable.Repeat(-1L, regions.Length).ToArray(),
        };
        foreach (var war in s.Wars) world.SetWar(countryIndex[war.Attacker], countryIndex[war.Defender], true);
        return world;
    }

    private static Dictionary<string, int> Index(IEnumerable<string> ids) =>
        ids.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i, StringComparer.Ordinal);
}
