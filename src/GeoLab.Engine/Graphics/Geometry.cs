using System.Numerics;

namespace GeoLab.Engine.Graphics;

public readonly record struct Rect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public Vector2 Center => new(X + Width / 2, Y + Height / 2);
    public bool Contains(Vector2 p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
    public Rect Inset(float by) => Inset(by, by);
    public Rect Moved(Vector2 by) => this with { X = X + by.X, Y = Y + by.Y };
    public Rect Inset(float x, float y) => new(X + x, Y + y, Math.Max(0, Width - 2 * x), Math.Max(0, Height - 2 * y));
    public Rect Intersect(Rect o)
    {
        float x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        return new Rect(x, y, Math.Max(0, Math.Min(Right, o.Right) - x), Math.Max(0, Math.Min(Bottom, o.Bottom) - y));
    }
}

public readonly record struct Color(float R, float G, float B, float A = 1)
{
    public static readonly Color White = new(1, 1, 1);
    public static readonly Color Black = new(0, 0, 0);

    /// <summary>Parses #RRGGBB.</summary>
    public static Color Parse(string hex)
    {
        int v = Convert.ToInt32(hex.TrimStart('#'), 16);
        return new Color((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f);
    }

    public Color WithAlpha(float alpha) => this with { A = alpha };
    public Color Fade(float by) => this with { A = A * by };
    public Color Mix(Color o, float t) => new(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t, A + (o.A - A) * t);
}

public static class Polygon
{
    public static float SignedArea(ReadOnlySpan<Vector2> ring)
    {
        float area = 0;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++) area += ring[j].X * ring[i].Y - ring[i].X * ring[j].Y;
        return area / 2;
    }

    public static bool Contains(ReadOnlySpan<Vector2> ring, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            if (ring[i].Y > p.Y != ring[j].Y > p.Y &&
                p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) inside = !inside;
        }
        return inside;
    }

    /// <summary>Splits a simple polygon into triangles by ear clipping. Accepts either winding.</summary>
    public static int[] Triangulate(ReadOnlySpan<Vector2> ring)
    {
        var points = ring.ToArray();
        var left = Enumerable.Range(0, points.Length).ToList();
        if (SignedArea(ring) < 0) left.Reverse();
        var triangles = new List<int>((points.Length - 2) * 3);
        while (left.Count > 3)
        {
            int ear = FindEar(points, left);
            // Only a self-touching outline has no ear. Clip anyway so drawing degrades gracefully.
            if (ear < 0) ear = 0;
            int n = left.Count;
            triangles.AddRange([left[(ear + n - 1) % n], left[ear], left[(ear + 1) % n]]);
            left.RemoveAt(ear);
        }
        if (left.Count == 3) triangles.AddRange(left);
        return [.. triangles];
    }

    private static int FindEar(Vector2[] points, List<int> left)
    {
        int n = left.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = points[left[(i + n - 1) % n]], b = points[left[i]], c = points[left[(i + 1) % n]];
            if (Cross(a, b, c) <= 0) continue;
            bool clear = true;
            for (int k = 0; k < n && clear; k++)
            {
                if (k == i || k == (i + 1) % n || k == (i + n - 1) % n) continue;
                var p = points[left[k]];
                clear = !(Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0);
            }
            if (clear) return i;
        }
        return -1;
    }

    private static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
}
