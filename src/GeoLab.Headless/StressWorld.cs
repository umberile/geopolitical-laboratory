using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;

/// <summary>
/// Generates a world of any size, to find out what the simulation can carry. Regions form a grid,
/// countries are blocks of it, and a chosen number of wars are fought at once.
/// </summary>
internal static class StressWorld
{
    public static ScenarioFile Build(int regions, int countries, int formations, int wars, ulong seed)
    {
        var random = new DeterministicRandom(seed);
        int Roll(int what, int which, int low, int high) => random.Range(RandomStream.AttackFriction, which, what, 0, low, high);

        int width = (int)Math.Ceiling(Math.Sqrt(regions * 1.6)), height = (regions + width - 1) / width;
        int down = Math.Max(1, (int)Math.Round(Math.Sqrt(countries * (double)height / width))), across = (countries + down - 1) / down;
        int CountryAt(int i) => Math.Min(countries - 1, i / width * down / height * across + i % width * across / width);
        string Id(int i) => $"r{i}";

        var land = Enumerable.Range(0, regions).ToLookup(CountryAt);
        var used = land.Select(g => g.Key).Order().ToArray();
        var regionDefs = new List<RegionDef>();
        for (int i = 0; i < regions; i++)
        {
            int x = i % width * 400, y = i / width * 400;
            int c = CountryAt(i), place = land[c].TakeWhile(r => r != i).Count(), size = land[c].Count();
            bool capital = place == size / 2;
            regionDefs.Add(new RegionDef
            {
                Id = Id(i), Name = $"Region {i}", Owner = $"c{c}", Terrain = capital ? Terrain.Urban : (Terrain)Math.Min(3, Roll(1, i, 0, 6)),
                Infrastructure = Roll(2, i, 5000, 9000), Industry = Roll(3, i, 1, 20), DepotCapacity = capital || place % 9 == 4 ? 20_000 : 0, Capital = capital,
                Center = [x + 200, y + 200], Polygon = [x, y, x + 400, y, x + 400, y + 400, x, y + 400],
            });
        }
        var roads = new List<ConnectionDef>();
        for (int i = 0; i < regions; i++)
        {
            if (i % width + 1 < width && i + 1 < regions) roads.Add(new ConnectionDef { A = Id(i), B = Id(i + 1), LengthKm = Roll(4, i, 40, 90), Capacity = Roll(5, i, 3000, 9000) });
            if (i + width < regions) roads.Add(new ConnectionDef { A = Id(i), B = Id(i + width), LengthKm = Roll(6, i, 40, 90), Capacity = Roll(7, i, 3000, 9000) });
        }

        // Neighbours fight each other. Pairs are taken from across the map, not from one corner.
        var borders = roads.Select(r => (A: CountryAt(int.Parse(r.A[1..])), B: CountryAt(int.Parse(r.B[1..])))).Where(p => p.A != p.B)
            .Select(p => (A: Math.Min(p.A, p.B), B: Math.Max(p.A, p.B))).Distinct().OrderBy(p => Roll(8, p.A * 1000 + p.B, 0, 1_000_000)).Take(wars).ToList();
        // The attackers are strong enough to break through, so that the measured world is a busy one.
        var strong = borders.Select(p => p.A).ToHashSet();
        var weak = borders.Select(p => p.B).ToHashSet();
        var share = used.SelectMany(c => Enumerable.Repeat(c, strong.Contains(c) ? 5 : weak.Contains(c) ? 2 : 1)).ToArray();

        return new ScenarioFile
        {
            FormatVersion = ScenarioFile.CurrentFormat, Id = "stress", Name = $"Generated world of {regions} regions", Start = new SimDate(2000, 1, 1),
            Countries = [.. used.Select(c => new CountryDef
            {
                Id = $"c{c}", Name = $"Country {c}", Code = $"C{c}", Aggression = strong.Contains(c) ? 9000 : Roll(9, c, 3000, 6000), AttackThreshold = strong.Contains(c) ? 10_000 : Roll(10, c, 12_000, 17_000),
                SupplyStock = new() { ["supplies"] = 100_000 }, SupplyPerDay = new() { ["supplies"] = 4000 }, ManpowerStock = 30_000, ManpowerPerDay = 300, Objectives = [.. borders.Where(p => p.A == c).Select(p => new ObjectiveDef { Region = regionDefs.First(r => r.Capital && r.Owner == $"c{p.B}").Id, Priority = 9000 })],
                EquipmentStock = new() { ["guns"] = 200 }, EquipmentPer100Days = new() { ["guns"] = 300 },
            })],
            Wars = [.. borders.Select(p => new WarDef { Attacker = $"c{p.A}", Defender = $"c{p.B}" })],
            Regions = regionDefs, Connections = roads,
            Equipment = [new EquipmentDef { Id = "guns", Name = "Guns", Attack = 35, Defense = 25 }],
            Supplies = [new SupplyDef { Id = "supplies", Name = "Supplies", AttackWithout = 2000, DefenseWithout = 3000, SpeedWithout = 5000, DaysToAttack = 12_000, DaysToAbandon = 1500 }],
            Templates = [new TemplateDef
            {
                Id = "division", Name = "Division", Personnel = 12_000, SpeedKmPerDay = 60, Equipment = new() { ["guns"] = 200 },
                Supplies = new() { ["supplies"] = new() { Idle = 60, Moving = 400, Combat = 900 } },
            }],
            Formations = [.. Enumerable.Range(0, formations).Select(i =>
            {
                int c = share[i % share.Length];
                int place = land[c].ElementAt(Roll(11, i, 0, land[c].Count() - 1));
                return new FormationDef { Id = $"f{i}", Name = $"Division {i}", ShortName = $"{i}", Country = $"c{c}", Template = "division", Region = Id(place), Training = Roll(12, i, 4000, 7000) };
            })],
        };
    }
}
