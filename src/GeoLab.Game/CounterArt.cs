using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>
/// Armies as shields, which suit any century: the owner's colour, marks for the kind of army, and a
/// bar below for how much fight is left in it. Several armies of one country become a stack with their
/// number.
/// </summary>
internal static class CounterArt
{
    /// <summary>A counter's place on the map. The shield fills its height, with room for the bar below.</summary>
    public static readonly Vector2 Size = new(30, 30);

    /// <summary>The right half of a shield from its top middle to its point, as shares of width and height.</summary>
    private static readonly Vector2[] Half =
        [new(0, 0.05f), new(0.25f, 0.04f), new(0.45f, 0), new(0.5f, 0.04f), new(0.5f, 0.45f), new(0.47f, 0.60f), new(0.40f, 0.74f), new(0.28f, 0.87f), new(0.14f, 0.96f), new(0, 1)];

    public static Color Condition(int bps) => bps >= 6500 ? Look.Good : bps >= 4000 ? Look.Fair : Look.Poor;

    public static Color SupplyColor(SupplyStatus s) => s switch
    {
        SupplyStatus.Full or SupplyStatus.Adequate => Look.Good,
        SupplyStatus.Strained => Look.Fair,
        _ => Look.Poor,
    };

    /// <summary>What a counter covers with its bar, and with the second shield behind a stack. This is where it can be clicked.</summary>
    public static Rect Area(Vector2 at, float size, bool stack)
    {
        float u = size / Size.Y;
        return new Rect(at.X - 15 * u, at.Y - (stack ? 19 : 17) * u, (stack ? 32 : 30) * u, (stack ? 37 : 35) * u);
    }

    /// <summary>One army, or several of one country, with their number.</summary>
    /// <param name="full">Shows the condition even if there is nothing wrong with it.</param>
    public static void Draw(Canvas c, Rect r, IReadOnlyList<Formation> group, Color country, bool selected, Font digits, bool full)
    {
        int organization = (int)group.Average(f => f.Organization);
        var supply = group.Max(f => f.Supply);
        float alpha = group.All(f => f.Destroyed) ? 0.35f : group.All(f => f.Retreating) ? 0.65f : 1;
        float u = r.Height / Size.Y;
        var body = new Rect(r.Center.X - 13 * u, r.Y - 1 * u, 26 * u, 27 * u);
        var ink = Look.InkOn(country).WithAlpha(alpha);

        if (group.Count > 1)
        {
            var behind = body.Moved(new Vector2(3, -2.4f) * u);
            Shield(c, behind.Inset(-1 * u), Look.MapInk.WithAlpha(0.35f * alpha));
            Shield(c, behind, Look.MapHalo.WithAlpha(alpha));
            Shield(c, behind.Inset(1.7f * u), country.Mix(Look.MapHalo, 0.35f).WithAlpha(alpha));
        }
        if (selected)
        {
            Shield(c, body.Inset(-6 * u), Look.Chosen.WithAlpha(0.35f));
            Shield(c, body.Inset(-3.6f * u), Look.Chosen);
        }
        Shield(c, body.Inset(-2 * u).Moved(new(0, 1.6f * u)), Look.MapInk.WithAlpha(0.18f * alpha));
        Shield(c, body.Inset(-1 * u).Moved(new(0, 0.4f * u)), Look.MapInk.WithAlpha((selected ? 1 : 0.5f) * alpha));
        Shield(c, body, Look.MapHalo.WithAlpha(alpha));
        Shield(c, body.Inset(1.9f * u), country.WithAlpha(alpha));
        if (group.Count == 1) Symbol(c, body.Inset(1.9f * u), group[0].Template.Symbol, ink, Math.Max(1.3f, 2.1f * u));
        else c.Text(digits, group.Count.ToString(), new(body.Center.X, body.Center.Y - 1.2f * u - digits.LineHeight(15.5f * u) / 2), 15.5f * u, ink, Align.Center);

        if (full || selected || Condition(organization) != Look.Good)
        {
            var bar = new Rect(body.X + 1 * u, r.Bottom - 4.4f * u, body.Width - 2 * u, 7 * u);
            c.FillRound(bar.Inset(-0.8f * u), bar.Height / 2 + 0.8f * u, Look.MapInk.WithAlpha(0.35f * alpha));
            c.FillRound(bar, bar.Height / 2, Look.MapHalo.WithAlpha(alpha));
            bar = bar.Inset(1.2f * u);
            c.FillRound(bar, bar.Height / 2, Look.MapInk.WithAlpha(0.85f * alpha));
            c.FillRound(bar with { Width = Math.Max(bar.Height, bar.Width * organization / 10_000f) }, bar.Height / 2, Condition(organization).WithAlpha(alpha));
        }
        if (supply >= SupplyStatus.Strained)
        {
            var mark = new Vector2(body.X + 0.5f * u, body.Y + 1.5f * u);
            c.FillEllipse(mark, 5 * u, 5 * u, Look.MapInk.WithAlpha(alpha));
            c.FillEllipse(mark, 3.8f * u, 3.8f * u, SupplyColor(supply).WithAlpha(alpha));
        }
    }

    /// <summary>Where the number on a mark is drawn, so that it can be clicked too.</summary>
    public static Rect NumberArea(Font font, Rect r, int count)
    {
        float width = Math.Max(15, font.Measure(count.ToString(), 11) + 8);
        return new Rect(r.Right - width * 0.72f, r.Bottom - 11, width, 14);
    }

    /// <summary>How many a mark stands for, on its lower edge.</summary>
    public static void Number(Canvas c, Font font, Rect r, int count)
    {
        if (count < 2) return;
        string text = count.ToString();
        var pill = NumberArea(font, r, count);
        c.FillRound(pill.Inset(-1), 8, Look.MapHalo);
        c.FillRound(pill, 7, Look.MapInk);
        c.Text(font, text, new(pill.Center.X, pill.Center.Y - font.LineHeight(11) / 2), 11, Look.MapHalo, Align.Center);
    }

    /// <summary>A fight: crossed swords, inside a ring split between the attackers, clockwise from the top, and the defenders.</summary>
    public static void Fight(Canvas c, Vector2 at, float radius, float share, Color attacker, Color defender)
    {
        c.FillEllipse(at, radius, radius, Look.MapHalo);
        c.FillEllipse(at, radius * 0.93f, radius * 0.93f, Look.MapInk);
        float width = radius * 0.27f;
        c.StrokeEllipse(at, radius * 0.77f, radius * 0.77f, defender, width);
        Arc(c, at, radius * 0.77f, share, attacker, width);
        foreach (float turn in (float[])[0, share])
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * turn);
            c.Line(at + new Vector2(sin, -cos) * radius * 0.6f, at + new Vector2(sin, -cos) * radius * 0.95f, Look.MapHalo, radius * 0.13f);
        }
        CrossedSwords(c, at, radius * 0.46f, Look.MapHalo);
    }

    /// <summary>The glow around a fight. It lies under all armies, so that it does not stain them.</summary>
    public static void Glow(Canvas c, Vector2 at, float radius, float pulse) =>
        c.FillEllipse(at, radius * (1.45f + 0.25f * pulse), radius * (1.45f + 0.25f * pulse), Look.Clash.WithAlpha(0.30f));

    private static void Arc(Canvas c, Vector2 at, float radius, float share, Color color, float width)
    {
        const int steps = 28;
        int count = (int)MathF.Ceiling(steps * Math.Clamp(share, 0, 1));
        if (count == 0) return;
        Span<Vector2> points = stackalloc Vector2[count + 1];
        for (int i = 0; i <= count; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * share * i / count);
            points[i] = at + new Vector2(sin, -cos) * radius;
        }
        c.Polyline(points, color, width);
    }

    private static void Shield(Canvas c, Rect r, Color color)
    {
        Span<Vector2> edge = stackalloc Vector2[Half.Length * 2 - 2];
        for (int i = 0; i < Half.Length; i++)
        {
            float x = Half[i].X * r.Width, y = r.Y + Half[i].Y * r.Height;
            edge[i] = new(r.Center.X + x, y);
            if (i > 0 && i < Half.Length - 1) edge[^i] = new(r.Center.X - x, y);
        }
        Solid(c, edge, color);
    }

    /// <summary>Crossed arms, a ring for mounted or armoured troops, and small marks near the point for special ones.</summary>
    private static void Symbol(Canvas c, Rect r, IReadOnlyList<SymbolMark> marks, Color ink, float width)
    {
        bool ring = marks.Contains(SymbolMark.Ellipse), crossed = marks.Contains(SymbolMark.Cross);
        bool special = marks.Any(m => m is SymbolMark.Dot or SymbolMark.Wings or SymbolMark.Peak), wings = marks.Contains(SymbolMark.Wings);
        var at = new Vector2(r.Center.X, r.Y + r.Height * (wings ? 0.31f : special ? 0.34f : 0.43f));
        float radius = r.Width * (wings ? 0.21f : special ? 0.24f : 0.30f), arm = ring ? radius * 0.71f : radius * 0.95f;
        float low = r.Y + r.Height * 0.78f, half = r.Width * 0.22f;
        if (ring && marks.Count == 1) c.FillEllipse(at, radius * 0.36f, radius * 0.36f, ink);
        foreach (var mark in marks)
        {
            switch (mark)
            {
                case SymbolMark.Cross:
                    c.Line(at - new Vector2(arm, arm), at + new Vector2(arm, arm), ink, width);
                    c.Line(at - new Vector2(arm, -arm), at + new Vector2(arm, -arm), ink, width);
                    break;
                case SymbolMark.Slash when !crossed:
                    c.Line(at - new Vector2(arm, -arm), at + new Vector2(arm, -arm), ink, width);
                    break;
                case SymbolMark.Ellipse:
                    c.StrokeEllipse(at, radius, radius, ink, width);
                    break;
                case SymbolMark.Dot:
                    c.FillEllipse(new(at.X, low - width * 0.4f), width, width, ink);
                    break;
                case SymbolMark.Wings:
                    c.Polyline([new(at.X - half * 1.15f, r.Y + r.Height * 0.70f), new(at.X, r.Y + r.Height * 0.81f), new(at.X + half * 1.15f, r.Y + r.Height * 0.70f)], ink, width);
                    break;
                case SymbolMark.Peak:
                    c.FillTriangle(new(at.X, low - half * 1.1f), new(at.X + half * 0.9f, low + half * 0.3f), new(at.X - half * 0.9f, low + half * 0.3f), ink);
                    break;
            }
        }
    }

    /// <summary>Two blades, where a battle is being fought.</summary>
    private static void CrossedSwords(Canvas c, Vector2 at, float s, Color color)
    {
        foreach (int side in (int[])[-1, 1])
        {
            Vector2 On(float along, float across) => at + new Vector2(side * (along - across), -(along + across)) * s * 0.7071f;
            c.Line(On(-1, 0), On(1, 0), color, s * 0.24f);
            c.Line(On(-0.5f, -0.36f), On(-0.5f, 0.36f), color, s * 0.2f);
        }
    }

    /// <summary>Fills an outline whose every point can be seen from its middle, with a soft edge.</summary>
    private static void Solid(Canvas c, ReadOnlySpan<Vector2> edge, Color color)
    {
        int n = edge.Length;
        Span<Vector2> points = stackalloc Vector2[n + 1];
        Span<int> triangles = stackalloc int[n * 3];
        edge.CopyTo(points);
        for (int i = 0; i < n; i++)
        {
            points[n] += edge[i] / n;
            (triangles[i * 3], triangles[i * 3 + 1], triangles[i * 3 + 2]) = (n, i, (i + 1) % n);
        }
        c.FillTriangles(points, triangles, color);
        c.Polyline(edge, color.Fade(0.6f), 0.8f, closed: true);
    }

    /// <summary>An aircraft seen from above, pointing up.</summary>
    public static void Plane(Canvas c, Vector2 at, float size, Color color)
    {
        Solid(c, [at + new Vector2(0, -size), at + new Vector2(size * 0.18f, -size * 0.6f), at + new Vector2(size * 0.18f, size * 0.85f), at + new Vector2(-size * 0.18f, size * 0.85f), at + new Vector2(-size * 0.18f, -size * 0.6f)], color);
        Solid(c, [at + new Vector2(0, -size * 0.38f), at + new Vector2(size, size * 0.32f), at + new Vector2(size, size * 0.54f), at + new Vector2(0, size * 0.24f), at + new Vector2(-size, size * 0.54f), at + new Vector2(-size, size * 0.32f)], color);
        Solid(c, [at + new Vector2(0, size * 0.46f), at + new Vector2(size * 0.48f, size), at + new Vector2(-size * 0.48f, size)], color);
    }

    /// <summary>The same for the map, with a rim that lifts it off land of any colour.</summary>
    public static void PlaneOnMap(Canvas c, Vector2 at, float size, Color color)
    {
        foreach (var step in (ReadOnlySpan<Vector2>)[new(1.6f, 0), new(-1.6f, 0), new(0, 1.6f), new(0, -1.6f)]) Plane(c, at + step, size, Look.MapHalo);
        Plane(c, at + new Vector2(0, 0.6f), size, Look.MapInk);
        Plane(c, at, size * 0.94f, color);
    }
}
