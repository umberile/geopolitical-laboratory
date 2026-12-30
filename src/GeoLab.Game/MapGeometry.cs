using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>A stretch of border between two regions, or a coast when <see cref="B"/> is -1.</summary>
/// <param name="Normals">Unit vectors at each point, toward region A.</param>
internal sealed record Border(int A, int B, bool River, Vector2[] Points, Vector2[] Normals);

internal sealed record RegionShape(Vector2[] Ring, int[] Triangles, Vector2 Center, (Vector2 At, float Turn)[] TerrainMarks, Patch[] Islands);

/// <summary>A piece of land without a part in the simulation: an island, or a neighbouring country.</summary>
internal sealed record Patch(Vector2[] Ring, int[] Triangles);

/// <summary>Drawing data derived once from the scenario's region outlines.</summary>
internal sealed class MapGeometry
{
    public RegionShape[] Regions { get; }
    public List<Border> Borders { get; } = [];
    /// <summary>Closed, softened shorelines, one per landmass.</summary>
    public List<Vector2[]> Coasts { get; } = [];
    public Patch[] Backdrop { get; }
    public Vector2[][] Rivers { get; }
    public Rect Bounds { get; }

    public MapGeometry(World w)
    {
        // Large theaters get sparser terrain symbols, so the total stays about the same.
        double wide = Extent(w, 0), high = Extent(w, 1);
        float spread = (float)Math.Max(1, Math.Sqrt(wide * high / 1.8e8));
        Regions = w.Regions.Select(r => Shape(r, spread)).ToArray();
        Backdrop = [.. w.Scenario.Presentation.Backdrop.Land.Where(p => p.Length >= 6).Select(Cut)];
        Rivers = [.. w.Scenario.Presentation.Backdrop.Rivers.Where(p => p.Length >= 4).Select(Points)];

        var owners = new Dictionary<(Vector2, Vector2), int>();
        foreach (var r in w.Regions)
        {
            var ring = Regions[r.Index].Ring;
            for (int i = 0; i < ring.Length; i++) owners[(ring[i], ring[(i + 1) % ring.Length])] = r.Index;
        }
        // With every ring wound the same way, a neighbour lists the shared segment in reverse.
        int Across(Vector2 a, Vector2 b) => owners.TryGetValue((b, a), out int other) ? other : -1;

        var coast = new List<(Vector2 A, Vector2 B)>();
        foreach (var r in w.Regions)
        {
            var ring = Regions[r.Index].Ring;
            int n = ring.Length;
            int start = 0;
            while (start < n && Across(ring[start], ring[(start + 1) % n]) == Across(ring[(start + n - 1) % n], ring[start])) start++;
            start %= n;
            for (int i = 0; i < n;)
            {
                int other = Across(ring[(start + i) % n], ring[(start + i + 1) % n]);
                var chain = new List<Vector2> { ring[(start + i) % n] };
                while (i < n && Across(ring[(start + i) % n], ring[(start + i + 1) % n]) == other)
                {
                    chain.Add(ring[(start + ++i) % n]);
                }
                if (other < 0) for (int k = 1; k < chain.Count; k++) coast.Add((chain[k - 1], chain[k]));
                if (other >= 0 && other < r.Index) continue;
                bool river = other >= 0 && w.ConnectionBetween(r.Index, other) is { Def.River: true };
                Borders.Add(new Border(r.Index, other, river, [.. chain], Normals(chain)));
            }
        }
        LinkCoasts(coast);
        foreach (var island in Regions.SelectMany(r => r.Islands)) Coasts.Add(Smooth(island.Ring));

        var all = Regions.SelectMany(s => s.Ring.Concat(s.Islands.SelectMany(i => i.Ring))).ToList();
        float x0 = all.Min(p => p.X), y0 = all.Min(p => p.Y), x1 = all.Max(p => p.X), y1 = all.Max(p => p.Y);
        Bounds = new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    public int RegionAt(Vector2 world)
    {
        for (int i = 0; i < Regions.Length; i++) if (Polygon.Contains(Regions[i].Ring, world) || Array.Exists(Regions[i].Islands, p => Polygon.Contains(p.Ring, world))) return i;
        return -1;
    }

    private static double Extent(World w, int axis)
    {
        var values = w.Regions.SelectMany(r => r.Def.Polygon.Where((_, i) => i % 2 == axis)).ToList();
        return (double)values.Max() - values.Min();
    }

    private static RegionShape Shape(Region r, float spread)
    {
        var (ring, triangles) = Cut(r.Def.Polygon);
        return new RegionShape(ring, triangles, new(r.Def.Center[0], r.Def.Center[1]), Marks(r, ring, spread), [.. r.Def.Islands.Select(Cut)]);
    }

    private static Patch Cut(int[] outline)
    {
        var ring = Points(outline);
        if (Polygon.SignedArea(ring) < 0) Array.Reverse(ring);
        return new Patch(ring, Polygon.Triangulate(ring));
    }

    private static Vector2[] Points(int[] pairs)
    {
        var points = new Vector2[pairs.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = new(pairs[i * 2], pairs[i * 2 + 1]);
        return points;
    }

    /// <summary>Scatters terrain symbols inside the region, always in the same places.</summary>
    private static (Vector2, float)[] Marks(Region r, Vector2[] ring, float spread)
    {
        float spacing = r.Def.Terrain switch { Terrain.Plains => 0, Terrain.Urban => 105, Terrain.Mountains => 105, _ => 90 };
        if (spacing == 0) return [];
        spacing *= spread;
        var random = new Random(r.Index * 7919 + 17);
        var marks = new List<(Vector2, float)>();
        float x0 = ring.Min(p => p.X), y0 = ring.Min(p => p.Y), x1 = ring.Max(p => p.X), y1 = ring.Max(p => p.Y);
        for (float y = y0; y < y1; y += spacing)
        {
            for (float x = x0; x < x1; x += spacing)
            {
                var at = new Vector2(x + random.NextSingle() * spacing * 0.8f, y + random.NextSingle() * spacing * 0.8f);
                float turn = random.NextSingle();
                bool clear = ring.All(q => Vector2.Distance(q, at) > 45 * spread);
                if (clear && Polygon.Contains(ring, at)) marks.Add((at, turn));
            }
        }
        return [.. marks];
    }

    private static Vector2[] Normals(List<Vector2> chain)
    {
        var normals = new Vector2[chain.Count];
        for (int i = 0; i < chain.Count; i++)
        {
            var along = chain[Math.Min(i + 1, chain.Count - 1)] - chain[Math.Max(i - 1, 0)];
            // A closed chain of one point pair cannot occur, so the length is never zero.
            normals[i] = Vector2.Normalize(new Vector2(-along.Y, along.X));
        }
        return normals;
    }

    /// <summary>Rounds off small inlets so wide shoreline echoes stay smooth.</summary>
    private static Vector2[] Smooth(Vector2[] loop)
    {
        int n = loop.Length;
        for (int pass = 0; pass < 12; pass++)
        {
            var next = new Vector2[n];
            for (int i = 0; i < n; i++) next[i] = (loop[(i + n - 1) % n] + 2 * loop[i] + loop[(i + 1) % n]) / 4;
            loop = next;
        }
        return loop;
    }

    private void LinkCoasts(List<(Vector2 A, Vector2 B)> segments)
    {
        var from = segments.GroupBy(s => s.A).ToDictionary(g => g.Key, g => new Queue<Vector2>(g.Select(s => s.B)));
        foreach (var (start, _) in segments)
        {
            var loop = new List<Vector2>();
            var at = start;
            while (from.TryGetValue(at, out var next) && next.Count > 0)
            {
                loop.Add(at);
                at = next.Dequeue();
            }
            if (loop.Count > 2) Coasts.Add(Smooth([.. loop]));
        }
    }
}
