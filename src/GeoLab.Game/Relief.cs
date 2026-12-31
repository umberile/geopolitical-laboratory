using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>
/// The land and sea as they would look from high above, painted once from what the scenario says:
/// outlines, and the kind of land in each region. Mountains, fields and shallows are invented from
/// smooth random variation, always the same for the same map.
/// </summary>
internal sealed class Relief
{
    private const int Kinds = 6, TheaterPixels = 2800, BeyondPixels = 2000, SeaPixels = 1200, GroundCells = 700;
    private static readonly (Vector3 Low, Vector3 High)[] Tones = [.. Enum.GetValues<Terrain>().Select(t => (Vector(Look.Ground(t).Low), Vector(Look.Ground(t).High)))];

    private readonly Raster _ground;
    private readonly float[] _kinds;
    private readonly float _grain;

    /// <summary>The whole world drawn, theater and surroundings.</summary>
    public Rect Whole { get; }
    /// <summary>The part of it for which there are outlines. Beyond this nothing is known.</summary>
    public Rect Known { get; }
    public Rect Theater { get; }
    public Picture Sea { get; }
    /// <summary>Land everywhere, in less detail. It goes on under the sea, so shores can be cut from it exactly.</summary>
    public Picture Beyond { get; }
    public Rect BeyondFrame { get; }
    /// <summary>Land in the theater, in full detail.</summary>
    public Picture Land { get; }

    public Relief(World w, MapGeometry geometry)
    {
        var b = geometry.Bounds;
        // Hills and fields keep the same size on the screen whether the map shows a province or a planet.
        _grain = MathF.Sqrt(b.Width * b.Height / 1.9e8f);
        var around = geometry.Backdrop.Select(p => Around(p.Ring)).Aggregate(b, Union);
        Known = around;
        float margin = 0.25f * Math.Max(around.Width, around.Height);
        around = around.Inset(-margin);

        _ground = new Raster(around, GroundCells);
        _kinds = MixKinds(w, geometry);
        var sea = new Raster(around, SeaPixels);
        Sea = PaintSea(sea, geometry);
        Whole = sea.Frame;
        // As fine as if it covered everything, but only where there is land to cut from it.
        var beyond = new Raster(Known, (int)(BeyondPixels * Math.Max(Known.Width, Known.Height) / Math.Max(Whole.Width, Whole.Height)));
        BeyondFrame = beyond.Frame;
        Beyond = geometry.Backdrop.Length == 0 ? new Picture(1, 1, new byte[4]) : PaintLand(beyond, quiet: true);
        var theater = new Raster(b, TheaterPixels);
        Theater = theater.Frame;
        Land = PaintLand(theater);
    }

    // ---- Where each kind of land is ---------------------------------------------------------

    /// <summary>How much of each kind of land there is at every place, blending over region borders.</summary>
    private float[] MixKinds(World w, MapGeometry geometry)
    {
        const short beyond = Kinds + 1;
        var cells = new short[_ground.Width * _ground.Height];
        foreach (var patch in geometry.Backdrop) _ground.Fill(cells, patch.Ring, beyond);
        for (int i = 0; i < geometry.Regions.Length; i++)
        {
            short kind = (short)(1 + (int)w.Regions[i].Def.Terrain);
            _ground.Fill(cells, geometry.Regions[i].Ring, kind);
            foreach (var island in geometry.Regions[i].Islands) _ground.Fill(cells, island.Ring, kind);
        }

        var planes = new float[Kinds][];
        for (int k = 0; k < Kinds; k++) planes[k] = new float[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] == 0) continue;
            if (cells[i] <= Kinds)
            {
                planes[cells[i] - 1][i] = 1;
                continue;
            }
            // Nothing is known about land outside the theater, so it gets a likely mixture.
            var at = _ground.Center(i % _ground.Width, i / _ground.Width) / _grain;
            float height = Noise.Layers(at.X / 6200, at.Y / 6200, 3), wood = Noise.Layers(at.X / 1900 + 80, at.Y / 1900, 3);
            planes[(int)(height > 0.42f ? Terrain.Mountains : height > 0.17f ? Terrain.Hills : wood > 0.12f ? Terrain.Forest : Terrain.Plains)][i] = 1;
        }

        int reach = Math.Max(1, (int)MathF.Round(110 * _grain / _ground.Cell));
        foreach (float[] plane in planes) _ground.Blur(plane, reach);
        var mixed = new float[cells.Length * Kinds];
        for (int i = 0; i < cells.Length; i++)
        {
            float sum = planes.Sum(p => p[i]);
            for (int k = 0; k < Kinds; k++) mixed[i * Kinds + k] = sum > 1e-5f ? planes[k][i] / sum : k == 0 ? 1 : 0;
        }
        return mixed;
    }

    private void KindsAt(Vector2 world, Span<float> kinds)
    {
        float x = Math.Clamp((world.X - _ground.Frame.X) / _ground.Cell - 0.5f, 0, _ground.Width - 1.001f);
        float y = Math.Clamp((world.Y - _ground.Frame.Y) / _ground.Cell - 0.5f, 0, _ground.Height - 1.001f);
        int i = (int)x, j = (int)y, at = (j * _ground.Width + i) * Kinds, below = at + _ground.Width * Kinds;
        x -= i;
        y -= j;
        for (int k = 0; k < Kinds; k++)
        {
            float upper = _kinds[at + k] + (_kinds[at + Kinds + k] - _kinds[at + k]) * x, lower = _kinds[below + k] + (_kinds[below + Kinds + k] - _kinds[below + k]) * x;
            kinds[k] = upper + (lower - upper) * y;
        }
    }

    // ---- Painting ---------------------------------------------------------------------------

    /// <param name="quiet">Less colourful and a little darker, for land that only surrounds the map.</param>
    private Picture PaintLand(Raster r, bool quiet = false)
    {
        var heights = new float[r.Width * r.Height];
        var tones = new Vector3[heights.Length];
        var snow = Vector(Look.Snow);
        Parallel.For(0, r.Height, y =>
        {
            Span<float> kinds = stackalloc float[Kinds];
            for (int x = 0; x < r.Width; x++)
            {
                var world = r.Center(x, y);
                var p = world / _grain;
                // Bending the lookup makes woods and ranges wander instead of following borders.
                var bend = new Vector2(Noise.Layers(p.X / 380, p.Y / 380, 2), Noise.Layers(p.X / 380 + 90, p.Y / 380 + 40, 2)) * 210 * _grain;
                KindsAt(world + bend, kinds);
                float broad = Noise.At(p.X / 2300, p.Y / 2300), middle = Noise.Layers(p.X / 430, p.Y / 430, 3), fine = Noise.At(p.X / 60, p.Y / 60);
                float height = middle * 10;
                var tone = Vector3.Zero;
                for (int k = 0; k < Kinds; k++)
                {
                    float share = kinds[k];
                    if (share < 0.004f) continue;
                    float mix = 0.5f + broad * 0.5f + middle * 0.35f;
                    float peak = 0;
                    switch ((Terrain)k)
                    {
                        case Terrain.Plains:
                            mix += fine * 0.55f;
                            break;
                        case Terrain.Forest:
                            float crowns = Noise.At(p.X / 24, p.Y / 24);
                            mix += crowns * 0.9f + fine * 0.5f;
                            height += share * (crowns * 9 + 6);
                            break;
                        case Terrain.Hills:
                            float swell = Noise.Layers(p.X / 260 + 11, p.Y / 260, 4);
                            mix += swell * 0.5f;
                            height += share * 62 * swell;
                            break;
                        case Terrain.Mountains:
                            float crest = Noise.Ridges(p.X / 760, p.Y / 760 + 5, 5);
                            mix = crest;
                            height += share * 300 * crest;
                            peak = Math.Clamp((crest * share - 0.55f) * 4, 0, 1);
                            break;
                        case Terrain.Urban:
                            float blocks = Noise.At(p.X / 17, p.Y / 17);
                            mix += blocks * 1.1f;
                            height += share * blocks * 5;
                            break;
                        case Terrain.Marsh:
                            mix += fine * 1.3f;
                            break;
                    }
                    var (low, high) = Tones[k];
                    tone += share * Vector3.Lerp(Vector3.Lerp(low, high, Math.Clamp(mix, 0, 1)), snow, peak);
                }
                heights[y * r.Width + x] = height;
                tones[y * r.Width + x] = tone;
            }
        });

        var light = new Vector3(1.0f, 0.985f, 0.92f);
        var shade = new Vector3(0.20f, 0.27f, 0.36f);
        var pixels = new byte[heights.Length * 4];
        float step = 2 * r.Cell / _grain;
        Parallel.For(0, r.Height, y =>
        {
            int up = Math.Max(0, y - 1) * r.Width, down = Math.Min(r.Height - 1, y + 1) * r.Width;
            for (int x = 0; x < r.Width; x++)
            {
                int at = y * r.Width + x;
                float east = (heights[y * r.Width + Math.Min(r.Width - 1, x + 1)] - heights[y * r.Width + Math.Max(0, x - 1)]) / step, south = (heights[down + x] - heights[up + x]) / step;
                // The light falls from the upper left, as on most maps.
                float lit = (east + south) / MathF.Sqrt(1 + east * east + south * south);
                var tone = tones[at];
                if (quiet) tone = Vector3.Lerp(tone, Vector(Look.Beyond), 0.6f);
                tone = lit > 0 ? Vector3.Lerp(tone, light, Math.Min(0.5f, lit * 0.42f)) : Vector3.Lerp(tone, shade, Math.Min(0.62f, -lit * 0.55f));
                Write(pixels, at, tone);
            }
        });
        return new Picture(r.Width, r.Height, pixels);
    }

    private Picture PaintSea(Raster r, MapGeometry geometry)
    {
        var land = new short[r.Width * r.Height];
        foreach (var patch in geometry.Backdrop) r.Fill(land, patch.Ring, 1);
        foreach (var shape in geometry.Regions)
        {
            r.Fill(land, shape.Ring, 1);
            foreach (var island in shape.Islands) r.Fill(land, island.Ring, 1);
        }
        var distance = new float[land.Length];
        for (int i = 0; i < land.Length; i++) distance[i] = land[i] == 0 ? float.MaxValue / 2 : 0;
        r.Spread(distance);
        // Tight bays would show the edges of single cells.
        r.Blur(distance, 1);

        (float At, Vector3 Tone)[] steps = [(0, Vector(Look.Shore)), (130, Vector(Look.Shelf)), (620, Vector(Look.OpenSea)), (2600, Vector(Look.DeepSea))];
        var pixels = new byte[land.Length * 4];
        Parallel.For(0, r.Height, y =>
        {
            for (int x = 0; x < r.Width; x++)
            {
                var p = r.Center(x, y) / _grain;
                float away = distance[y * r.Width + x] / _grain * (1 + 0.55f * Noise.Layers(p.X / 1300, p.Y / 1300, 3)) + 160 * Math.Max(0, Noise.Layers(p.X / 700, p.Y / 700 + 30, 3));
                int k = 1;
                while (k < steps.Length - 1 && away > steps[k].At) k++;
                float t = Math.Clamp((away - steps[k - 1].At) / (steps[k].At - steps[k - 1].At), 0, 1);
                var tone = Vector3.Lerp(steps[k - 1].Tone, steps[k].Tone, t);
                Write(pixels, y * r.Width + x, tone * (1 + 0.035f * Noise.Layers(p.X / 160, p.Y / 420, 2)));
            }
        });
        return new Picture(r.Width, r.Height, pixels);
    }

    // ---- Small helpers ----------------------------------------------------------------------

    private static Vector3 Vector(Color c) => new(c.R, c.G, c.B);

    private static void Write(byte[] pixels, int at, Vector3 tone)
    {
        // A trace of grain hides the steps between neighbouring shades.
        float grain = ((at * 7919 ^ at >> 7) & 255) / 256f;
        tone = Vector3.Clamp(tone, Vector3.Zero, Vector3.One) * 255;
        pixels[at * 4] = (byte)Math.Min(255, tone.X + grain);
        pixels[at * 4 + 1] = (byte)Math.Min(255, tone.Y + grain);
        pixels[at * 4 + 2] = (byte)Math.Min(255, tone.Z + grain);
        pixels[at * 4 + 3] = 255;
    }

    private static Rect Around(Vector2[] ring)
    {
        float x = ring.Min(p => p.X), y = ring.Min(p => p.Y);
        return new Rect(x, y, ring.Max(p => p.X) - x, ring.Max(p => p.Y) - y);
    }

    private static Rect Union(Rect a, Rect b)
    {
        float x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new Rect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }
}
