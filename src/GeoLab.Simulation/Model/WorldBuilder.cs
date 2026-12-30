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
        var templates = s.Templates.ToDictionary(t => t.Id, StringComparer.Ordinal);

        var countries = s.Countries.Select((c, i) => new Country(i, c, s.Regions.Count)).ToArray();
        var regions = s.Regions.Select((r, i) => new Region(i, r)
        {
            Owner = countryIndex[r.Owner],
            Controller = countryIndex[r.Controller ?? r.Owner],
        }).ToArray();
        var connections = s.Connections
            .Select((c, i) => new Connection(i, c, regionIndex[c.A], regionIndex[c.B])).ToArray();
        foreach (var region in regions)
        {
            region.Links = connections
                .Where(c => c.A == region.Index || c.B == region.Index)
                .Select(c => new Link(c.A == region.Index ? c.B : c.A, c.Index))
                .OrderBy(l => l.Region)
                .ToImmutableArray();
            countries[region.Owner].InitialIndustry += region.Def.Industry;
        }

        var formations = s.Formations
            .Select((f, i) => new Formation(i, f, templates[f.Template], countryIndex[f.Country], regionIndex[f.Region]))
            .ToArray();
        foreach (var f in formations)
        {
            f.Personnel = (int)Fx.Mul(f.Template.Personnel, f.Def.Strength);
            int[] authorized = f.Template.Equipment.ToArray();
            for (int i = 0; i < 3; i++) f.Equipment[i] = (int)Fx.Mul(authorized[i], f.Def.Strength);
            f.Fuel = Fx.Mul(f.FuelCapacity, f.Def.Supply);
            f.Ammo = Fx.Mul(f.AmmoCapacity, f.Def.Supply);
            countries[f.Country].InitialPersonnel += f.Personnel;
        }

        int n = countries.Length;
        var atWar = new bool[n, n];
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
        foreach (var war in s.Wars)
        {
            int a = countryIndex[war.Attacker], b = countryIndex[war.Defender];
            atWar[a, b] = atWar[b, a] = true;
        }

        return new World
        {
            Scenario = s,
            Seed = seed,
            Random = new DeterministicRandom(seed),
            Countries = [.. countries],
            Regions = [.. regions],
            Connections = [.. connections],
            Formations = [.. formations],
            AtWar = atWar,
            Allied = allied,
            LastControlEvent = Enumerable.Repeat(-1, regions.Length).ToArray(),
            LastControlTick = Enumerable.Repeat(-1L, regions.Length).ToArray(),
        };
    }

    private static Dictionary<string, int> Index(IEnumerable<string> ids) =>
        ids.Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i, StringComparer.Ordinal);
}
