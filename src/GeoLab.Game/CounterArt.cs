using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>Military unit counters: a framed symbol, the echelon mark above and condition below.</summary>
internal static class CounterArt
{
    public static readonly Vector2 Size = new(38, 25);

    private static readonly Color Paper = Color.Parse("#EDE7D6");
    private static readonly Color Good = Color.Parse("#8FBF8A");
    private static readonly Color Fair = Color.Parse("#E0A83C");
    private static readonly Color Poor = Color.Parse("#E2664F");

    public static Color Condition(int bps) => bps >= 6500 ? Good : bps >= 4000 ? Fair : Poor;

    public static Color SupplyColor(SupplyStatus s) => s switch
    {
        SupplyStatus.Full or SupplyStatus.Adequate => Good,
        SupplyStatus.Strained => Fair,
        _ => Poor,
    };

    public static void Draw(Canvas c, Rect r, Formation f, Color country, bool selected, bool dimmed)
    {
        float alpha = dimmed ? 0.35f : f.Retreating ? 0.6f : 1;
        float u = r.Height / Size.Y;
        if (selected) c.FillRect(r.Inset(-3 * u), Color.White.WithAlpha(0.95f));
        c.FillRect(new Rect(r.X + 1.5f, r.Y + 2, r.Width, r.Height), Color.Black.WithAlpha(0.35f * alpha));
        c.FillRect(r, country.Mix(Color.Black, 0.35f).WithAlpha(alpha));

        var frame = new Rect(r.X + 2 * u, r.Y + 2 * u, r.Width - 4 * u, r.Height - 7 * u);
        c.FillRect(frame, country.Mix(Color.White, 0.12f).WithAlpha(alpha));
        c.StrokeRect(frame, Paper.WithAlpha(alpha), Math.Max(1, u));
        Symbol(c, frame, f.Template.Symbol, Paper.WithAlpha(alpha), Math.Max(1, 1.2f * u));

        // Organization along the bottom, with a warning block at the right when supply is short.
        var bar = new Rect(frame.X, r.Bottom - 4 * u, frame.Width, 2.5f * u);
        c.FillRect(bar, Color.Black.WithAlpha(0.45f * alpha));
        c.FillRect(bar with { Width = bar.Width * f.Organization / 10_000f }, Condition(f.Organization).WithAlpha(alpha));
        if (f.Supply >= SupplyStatus.Strained)
        {
            c.FillTriangle(new(r.Right - 9 * u, r.Y), new(r.Right, r.Y), new(r.Right, r.Y + 9 * u), SupplyColor(f.Supply).WithAlpha(alpha));
        }
    }

    /// <summary>An aircraft seen from above, pointing up.</summary>
    public static void Plane(Canvas c, Vector2 at, float size, Color color)
    {
        c.FillTriangle(at + new Vector2(0, -size), at + new Vector2(size * 0.24f, size * 0.9f), at + new Vector2(-size * 0.24f, size * 0.9f), color);
        c.FillTriangle(at + new Vector2(0, -size * 0.35f), at + new Vector2(size, size * 0.45f), at + new Vector2(-size, size * 0.45f), color);
        c.FillTriangle(at + new Vector2(0, size * 0.45f), at + new Vector2(size * 0.5f, size), at + new Vector2(-size * 0.5f, size), color);
    }

    public static void Symbol(Canvas c, Rect r, IReadOnlyList<SymbolMark> marks, Color ink, float width)
    {
        foreach (var mark in marks)
        {
            switch (mark)
            {
                case SymbolMark.Cross:
                    c.Line(new(r.X, r.Y), new(r.Right, r.Bottom), ink, width);
                    c.Line(new(r.X, r.Bottom), new(r.Right, r.Y), ink, width);
                    break;
                case SymbolMark.Slash:
                    c.Line(new(r.X, r.Bottom), new(r.Right, r.Y), ink, width);
                    break;
                case SymbolMark.Ellipse:
                    c.StrokeEllipse(r.Center, r.Width * 0.33f, r.Height * 0.3f, ink, width);
                    break;
                case SymbolMark.Dot:
                    float side = r.Height * 0.3f;
                    c.FillRect(new Rect(r.Center.X - side / 2, r.Center.Y - side / 2, side, side), ink);
                    break;
                case SymbolMark.Wings:
                    float low = r.Bottom - r.Height * 0.12f, up = r.Bottom - r.Height * 0.3f;
                    c.Line(new(r.Center.X - r.Width * 0.22f, up), new(r.Center.X, low), ink, width);
                    c.Line(new(r.Center.X, low), new(r.Center.X + r.Width * 0.22f, up), ink, width);
                    break;
                case SymbolMark.Peak:
                    c.FillTriangle(new(r.Center.X, r.Bottom - r.Height * 0.38f), new(r.Center.X + r.Width * 0.13f, r.Bottom), new(r.Center.X - r.Width * 0.13f, r.Bottom), ink);
                    break;
            }
        }
    }
}
