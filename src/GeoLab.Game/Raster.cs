using System.Numerics;
using GeoLab.Engine.Graphics;

namespace GeoLab.Game;

/// <summary>A part of the world divided into square cells.</summary>
internal sealed class Raster
{
    public Rect Frame { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>World units along one side of a cell.</summary>
    public float Cell { get; }

    public Raster(Rect frame, int longestSide)
    {
        Cell = Math.Max(frame.Width, frame.Height) / longestSide;
        Width = Math.Max(2, (int)MathF.Ceiling(frame.Width / Cell));
        Height = Math.Max(2, (int)MathF.Ceiling(frame.Height / Cell));
        Frame = new Rect(frame.X, frame.Y, Width * Cell, Height * Cell);
    }

    public Vector2 Center(int x, int y) => new(Frame.X + (x + 0.5f) * Cell, Frame.Y + (y + 0.5f) * Cell);

    /// <summary>Writes a value into every cell whose centre is inside an outline.</summary>
    public void Fill(short[] cells, Vector2[] ring, short value)
    {
        int from = Math.Max(0, (int)((ring.Min(p => p.Y) - Frame.Y) / Cell)), to = Math.Min(Height - 1, (int)((ring.Max(p => p.Y) - Frame.Y) / Cell));
        var crossings = new List<float>();
        for (int y = from; y <= to; y++)
        {
            float level = Center(0, y).Y;
            crossings.Clear();
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                if (ring[i].Y > level != ring[j].Y > level) crossings.Add((ring[j].X - ring[i].X) * (level - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X);
            }
            crossings.Sort();
            for (int k = 0; k + 1 < crossings.Count; k += 2)
            {
                int x0 = Math.Max(0, (int)MathF.Ceiling((crossings[k] - Frame.X) / Cell - 0.5f)), x1 = Math.Min(Width - 1, (int)MathF.Floor((crossings[k + 1] - Frame.X) / Cell - 0.5f));
                for (int x = x0; x <= x1; x++) cells[y * Width + x] = value;
            }
        }
    }

    /// <summary>
    /// Turns zeroes among large numbers into distances, in world units, from every cell to the
    /// nearest zero. Two sweeps with the steps of a chess knight are within two percent.
    /// </summary>
    public void Spread(float[] distance)
    {
        float side = Cell, corner = Cell * 1.4142f, knight = Cell * 2.2361f;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++) Relax(x, y, -1);
        }
        for (int y = Height - 1; y >= 0; y--)
        {
            for (int x = Width - 1; x >= 0; x--) Relax(x, y, 1);
        }

        void Relax(int x, int y, int d)
        {
            int at = y * Width + x;
            float best = distance[at];
            if (best <= 0) return;
            bool before = x + d >= 0 && x + d < Width, after = x - d >= 0 && x - d < Width, row = y + d >= 0 && y + d < Height;
            if (before) best = Math.Min(best, distance[at + d] + side);
            if (row)
            {
                int next = at + d * Width;
                best = Math.Min(best, distance[next] + side);
                if (before) best = Math.Min(best, distance[next + d] + corner);
                if (after) best = Math.Min(best, distance[next - d] + corner);
                if (x + 2 * d >= 0 && x + 2 * d < Width) best = Math.Min(best, distance[next + 2 * d] + knight);
                if (x - 2 * d >= 0 && x - 2 * d < Width) best = Math.Min(best, distance[next - 2 * d] + knight);
                if (y + 2 * d >= 0 && y + 2 * d < Height)
                {
                    if (before) best = Math.Min(best, distance[next + d * Width + d] + knight);
                    if (after) best = Math.Min(best, distance[next + d * Width - d] + knight);
                }
            }
            distance[at] = best;
        }
    }

    /// <summary>Softens a grid by averaging over neighbours, three times over, which is close to a bell curve.</summary>
    public void Blur(float[] cells, int reach)
    {
        var other = new float[cells.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            Parallel.For(0, Height, y => Average(cells, other, y * Width, 1, Width, reach));
            Parallel.For(0, Width, x => Average(other, cells, x, Width, Height, reach));
        }
    }

    private static void Average(float[] from, float[] to, int start, int step, int count, int reach)
    {
        float sum = 0;
        for (int i = -reach; i <= reach; i++) sum += from[start + Math.Clamp(i, 0, count - 1) * step];
        for (int i = 0; i < count; i++)
        {
            to[start + i * step] = sum / (2 * reach + 1);
            sum += from[start + Math.Min(count - 1, i + reach + 1) * step] - from[start + Math.Max(0, i - reach) * step];
        }
    }
}
