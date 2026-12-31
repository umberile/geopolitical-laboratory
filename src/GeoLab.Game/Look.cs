using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>
/// Every colour of the program: a living world seen from above, under panels of dark sea glass.
/// Scenarios choose the colours of their countries, and nothing else.
/// </summary>
internal static class Look
{
    // ---- Panels -----------------------------------------------------------------------------

    /// <summary>The typeface is a narrow one. Widened a little, it reads calmly.</summary>
    private const float Widened = 1.07f;

    /// <summary>Lets some of the blurred map through.</summary>
    private static readonly Color Glass = Color.Parse("#0C2E37").WithAlpha(0.82f);
    /// <summary>What a panel looks like over the brightest land. Text must be readable even there.</summary>
    private static readonly Color BrightGlass = Color.Parse("#C9CDB0").Mix(Glass.WithAlpha(1), Glass.A);

    public static Theme Theme(byte[] text, byte[] strong) => new()
    {
        Text = new Font(text, Widened),
        Strong = new Font(strong, Widened),
        Panel = Glass,
        Raised = Color.Parse("#2B5C68"),
        Edge = Color.Parse("#47757F"),
        Ink = Color.Parse("#F2F6F4"),
        Muted = Color.Parse("#B9CDCF"),
        Accent = Color.Parse("#8ED9CF"),
        OnAccent = Color.Parse("#0C2A33"),
        Shade = Color.Parse("#04141C").WithAlpha(0.42f),
    };

    public static readonly Color Good = Color.Parse("#7CCB8B");
    public static readonly Color Fair = Color.Parse("#F2C25E");
    public static readonly Color Poor = Color.Parse("#FF9C8A");

    /// <summary>A country's colour for text on a panel, made lighter if it would be hard to read there.</summary>
    public static Color TextOnPanel(Color c) => Lifted(c, 4.6f);

    /// <summary>The same for bars and small marks, which can stay closer to the colour on the map.</summary>
    public static Color MarkOnPanel(Color c) => Lifted(c, 2.1f);

    private static Color Lifted(Color c, float contrast)
    {
        while (Luminance(c) < Luminance(BrightGlass) || Contrast(c, BrightGlass) < contrast) c = c.Mix(Color.White, 0.08f);
        return c;
    }

    /// <summary>White where it can be read well on a colour, and near-black on paler ones.</summary>
    public static Color InkOn(Color c) => Contrast(Color.White, c) >= 3 ? Color.White : MapInk;

    private static float Contrast(Color a, Color b)
    {
        float x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05f) / (Math.Min(x, y) + 0.05f);
    }

    private static float Luminance(Color c)
    {
        static float Linear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        return 0.2126f * Linear(c.R) + 0.7152f * Linear(c.G) + 0.0722f * Linear(c.B);
    }

    // ---- Sea --------------------------------------------------------------------------------

    public static readonly Color DeepSea = Color.Parse("#1F5C87");
    public static readonly Color OpenSea = Color.Parse("#2E7BA8");
    public static readonly Color Shelf = Color.Parse("#62AFC9");
    public static readonly Color Shore = Color.Parse("#A9DDE0");
    public static readonly Color River = Color.Parse("#3C86AE");

    // ---- Land -------------------------------------------------------------------------------

    /// <summary>The two tones each kind of land varies between.</summary>
    public static (Color Low, Color High) Ground(Terrain t) => t switch
    {
        Terrain.Forest => (Color.Parse("#3F7A45"), Color.Parse("#74A558")),
        Terrain.Hills => (Color.Parse("#9DB56B"), Color.Parse("#CDB57C")),
        Terrain.Mountains => (Color.Parse("#8D8B6D"), Color.Parse("#B9AC9B")),
        Terrain.Urban => (Color.Parse("#B3A9A0"), Color.Parse("#D3CABF")),
        Terrain.Marsh => (Color.Parse("#6FAFA0"), Color.Parse("#A3C786")),
        _ => (Color.Parse("#A3CA78"), Color.Parse("#D8D592")),
    };

    public static readonly Color Snow = Color.Parse("#F6F5F0");
    /// <summary>The calm tone that land leans to where nothing can happen.</summary>
    public static readonly Color Beyond = Color.Parse("#A1A78F");
    public static readonly Color Scorched = Color.Parse("#2A1F1C");
    public static readonly Color Ember = Color.Parse("#E8683A");

    // ---- Map marks --------------------------------------------------------------------------

    public static readonly Color MapInk = Color.Parse("#17262B");
    public static readonly Color MapHalo = Color.Parse("#F7F4E6");
    public static readonly Color Chosen = Color.Parse("#A6F5E8");
    /// <summary>The line where enemies face each other. It is nobody's colour.</summary>
    public static readonly Color Front = Color.Parse("#FFF0CC");
    /// <summary>The glow where they fight.</summary>
    public static readonly Color Clash = Color.Parse("#FFB347");
    public static readonly Color Flash = Color.Parse("#FFE3AE");

    // ---- Relations map ----------------------------------------------------------------------

    /// <summary>The country the map is about.</summary>
    public static readonly Color Self = Color.Parse("#FFF6DC");
    public static readonly Color Ally = Color.Parse("#3F9A5B");
    public static readonly Color Calm = Color.Parse("#E6DDB8");
    public static readonly Color Tense = Color.Parse("#DDA13A");
    public static readonly Color Crisis = Color.Parse("#C9612F");
    public static readonly Color Foe = Color.Parse("#9C2A33");

    // ---- Supply map -------------------------------------------------------------------------

    public static readonly Color OutOfReach = Color.Parse("#B8413A");
    public static readonly Color BarelyReached = Color.Parse("#E9C46A");
    public static readonly Color WellReached = Color.Parse("#3F9E63");
    public static readonly Color NotOurs = Color.Parse("#4C5A60");
}
