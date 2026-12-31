using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>
/// How far every place is from the edge of the country that holds it. From this come the soft
/// bands along borders and the places for the countries' names. Worked out again only when a
/// region changes hands.
/// </summary>
internal sealed class Realms
{
    private const int Cells = 1000;
    private readonly Raster _raster;
    private readonly short[] _regions;
    private readonly float _band;
    private (int Controller, int Owner)[] _holders = [];
    private Task<(Picture, Picture, (Vector2, float)[][])>? _working;

    /// <summary>White, solid along the borders and clear inland, for a map seen from afar.</summary>
    public Picture Bands { get; private set; } = new(1, 1, new byte[4]);
    /// <summary>The same but narrower, for a map seen from close up.</summary>
    public Picture CloseBands { get; private set; } = new(1, 1, new byte[4]);
    public Rect Frame => _raster.Frame;
    /// <summary>Good places for each country's name and the largest size at which it fits there, in world units, best first.</summary>
    public (Vector2 At, float Size)[][] Names { get; private set; } = [];

    public Realms(MapGeometry geometry)
    {
        var b = geometry.Bounds;
        _raster = new Raster(b, Cells);
        _band = MathF.Sqrt(b.Width * b.Height) * 0.021f;
        _regions = new short[_raster.Width * _raster.Height];
        Array.Fill(_regions, (short)-1);
        for (int i = 0; i < geometry.Regions.Length; i++)
        {
            _raster.Fill(_regions, geometry.Regions[i].Ring, (short)i);
            foreach (var island in geometry.Regions[i].Islands) _raster.Fill(_regions, island.Ring, (short)i);
        }
    }

    /// <summary>The region at a place, or -1. Exact to about one cell.</summary>
    public int RegionAt(Vector2 world)
    {
        int x = (int)MathF.Floor((world.X - Frame.X) / _raster.Cell), y = (int)MathF.Floor((world.Y - Frame.Y) / _raster.Cell);
        return x < 0 || y < 0 || x >= _raster.Width || y >= _raster.Height ? -1 : _regions[y * _raster.Width + x];
    }

    /// <summary>
    /// Follows regions that changed hands. This takes long enough to be felt, so it happens in the
    /// background, and the old bands stay until the new ones are ready.
    /// </summary>
    public void Update(World w, bool wait = false)
    {
        if (_working is { } working && (wait || working.IsCompleted))
        {
            (Bands, CloseBands, Names) = working.GetAwaiter().GetResult();
            _working = null;
        }
        if (_working is not null || Current(w)) return;
        _holders = [.. w.Regions.Select(r => (r.Controller, r.Owner))];
        var holders = _holders;
        string[] countries = [.. w.Countries.Select(c => c.Name)];
        if (wait || Names.Length == 0) (Bands, CloseBands, Names) = Compute(holders, countries);
        else _working = Task.Run(() => Compute(holders, countries));
    }

    private bool Current(World w)
    {
        if (_holders.Length != w.Regions.Length) return false;
        for (int i = 0; i < _holders.Length; i++) if (_holders[i] != (w.Regions[i].Controller, w.Regions[i].Owner)) return false;
        return true;
    }

    private (Picture, Picture, (Vector2, float)[][]) Compute((int Controller, int Owner)[] holders, string[] countries)
    {
        int width = _raster.Width, height = _raster.Height;
        int Holder(int at) => _regions[at] < 0 ? -1 : holders[_regions[at]].Controller;

        var distance = new float[_regions.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x, holder = Holder(at);
                bool edge = holder < 0 || x == 0 || y == 0 || x == width - 1 || y == height - 1
                    || Holder(at - 1) != holder || Holder(at + 1) != holder || Holder(at - width) != holder || Holder(at + width) != holder;
                distance[at] = edge ? 0 : float.MaxValue / 2;
            }
        }
        _raster.Spread(distance);

        var depth = Depth(distance, Holder);
        return (Paint(distance, depth, 1), Paint(distance, depth, 0.42f), Place(holders, countries, distance));
    }

    /// <summary>How far from its edge the middle of the land around each cell is, without crossing a border or water.</summary>
    private float[] Depth(float[] distance, Func<int, int> holder)
    {
        var depth = new float[distance.Length];
        var open = new Stack<int>();
        var land = new List<int>();
        int width = _raster.Width;
        for (int start = 0; start < depth.Length; start++)
        {
            int country = holder(start);
            if (country < 0 || depth[start] > 0) continue;
            float deepest = 0;
            land.Clear();
            Visit(start);
            while (open.TryPop(out int at))
            {
                deepest = Math.Max(deepest, distance[at]);
                if (at % width > 0) Visit(at - 1);
                if (at % width < width - 1) Visit(at + 1);
                if (at >= width) Visit(at - width);
                if (at < depth.Length - width) Visit(at + width);
            }
            foreach (int at in land) depth[at] = deepest + _raster.Cell;

            void Visit(int at)
            {
                if (depth[at] > 0 || holder(at) != country) return;
                depth[at] = 1;
                land.Add(at);
                open.Push(at);
            }
        }
        return depth;
    }

    /// <summary>In narrow countries the band is narrower too, so that their land still shows.</summary>
    private Picture Paint(float[] distance, float[] depth, float share)
    {
        int width = _raster.Width, height = _raster.Height;
        var pixels = new byte[distance.Length * 4];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x;
                float band = Math.Max(_raster.Cell, Math.Min(_band, depth[at] * 0.7f) * share);
                float inland = Math.Clamp(distance[at] / band, 0, 1);
                float strength = 1 - inland * inland * (3 - 2 * inland);
                pixels[at * 4] = pixels[at * 4 + 1] = pixels[at * 4 + 2] = 255;
                pixels[at * 4 + 3] = (byte)(strength * 255);
            }
        });
        return new Picture(width, height, pixels);
    }

    /// <summary>Finds the widest clear stretches inside each country, looking at one block of cells after the other.</summary>
    private (Vector2, float)[][] Place((int Controller, int Owner)[] holders, string[] countries, float[] distance)
    {
        const int block = 24, kept = 90;
        var best = new Dictionary<(int Country, int Block), (Vector2 At, float Size)>();
        for (int y = 0; y < _raster.Height; y += 2)
        {
            for (int x = 0; x < _raster.Width;)
            {
                int start = x, holder = Holder(x);
                while (x < _raster.Width && Holder(x) == holder) x++;
                if (holder < 0) continue;
                float room = _raster.Cell / (countries[holder].Length * 0.5f + 1);
                for (int k = start; k < x; k++)
                {
                    float size = Math.Min(Math.Min(k - start, x - k) * room, distance[y * _raster.Width + k] * 0.9f);
                    var key = (holder, y / block * 1000 + k / block);
                    if (size > 0 && (!best.TryGetValue(key, out var known) || size > known.Size)) best[key] = (_raster.Center(k, y), size);
                }
            }

            // A country is not named on land it only occupies.
            int Holder(int x) => _regions[y * _raster.Width + x] is >= 0 and var region && holders[region].Owner == holders[region].Controller ? holders[region].Owner : -1;
        }
        return [.. countries.Select((_, i) => best.Where(b => b.Key.Country == i).Select(b => b.Value).OrderByDescending(b => b.Size).Take(kept).ToArray())];
    }
}
