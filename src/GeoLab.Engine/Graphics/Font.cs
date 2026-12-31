using StbTrueTypeSharp;

namespace GeoLab.Engine.Graphics;

/// <summary>One typeface. Decoding is delegated to StbTrueType; layout and caching are ours.</summary>
public sealed class Font
{
    private static int _nextId;
    private readonly StbTrueType.stbtt_fontinfo _info;
    private readonly Dictionary<int, int> _glyphs = [];
    private readonly Dictionary<int, int> _advances = [];
    private readonly int _ascent, _descent;
    private readonly float _stretch;

    internal int Id { get; } = _nextId++;

    /// <param name="stretch">Widens every letter by this factor.</param>
    public Font(byte[] data, float stretch = 1)
    {
        _stretch = stretch;
        _info = StbTrueType.CreateFont(data, 0) ?? throw new InvalidDataException("This is not a usable font.");
        unsafe
        {
            int ascent, descent, gap;
            StbTrueType.stbtt_GetFontVMetrics(_info, &ascent, &descent, &gap);
            _ascent = ascent;
            _descent = descent;
        }
    }

    internal float ScaleFor(float size) => StbTrueType.stbtt_ScaleForMappingEmToPixels(_info, size);
    public float Ascent(float size) => _ascent * ScaleFor(size);
    public float LineHeight(float size) => (_ascent - _descent) * ScaleFor(size);

    private int Glyph(int codepoint)
    {
        if (!_glyphs.TryGetValue(codepoint, out int glyph))
        {
            glyph = StbTrueType.stbtt_FindGlyphIndex(_info, codepoint);
            if (glyph == 0 && codepoint != '?') glyph = Glyph('?');
            _glyphs[codepoint] = glyph;
        }
        return glyph;
    }

    internal float Advance(int codepoint, float size)
    {
        if (!_advances.TryGetValue(codepoint, out int advance))
        {
            unsafe
            {
                int bearing;
                StbTrueType.stbtt_GetGlyphHMetrics(_info, Glyph(codepoint), &advance, &bearing);
            }
            _advances[codepoint] = advance;
        }
        return advance * ScaleFor(size) * _stretch;
    }

    /// <summary>Rasterizes a glyph at an exact pixel size, as 8-bit coverage.</summary>
    internal unsafe (byte[] Coverage, int Width, int Height, int OffsetX, int OffsetY) Rasterize(int codepoint, float size)
    {
        int glyph = Glyph(codepoint);
        float scale = ScaleFor(size), across = scale * _stretch;
        int x0, y0, x1, y1;
        StbTrueType.stbtt_GetGlyphBitmapBox(_info, glyph, across, scale, &x0, &y0, &x1, &y1);
        int width = x1 - x0, height = y1 - y0;
        if (width <= 0 || height <= 0) return ([], 0, 0, 0, 0);
        var coverage = new byte[width * height];
        fixed (byte* output = coverage) StbTrueType.stbtt_MakeGlyphBitmap(_info, output, width, height, width, across, scale, glyph);
        return (coverage, width, height, x0, y0);
    }

    /// <summary>Width of a single line. Tracking is extra space after each character.</summary>
    public float Measure(string text, float size, float tracking = 0)
    {
        float width = 0;
        foreach (var rune in text.EnumerateRunes()) width += Advance(rune.Value, size) + tracking;
        return Math.Max(0, width - tracking);
    }

    /// <summary>Breaks text into lines no wider than the limit, splitting only between words.</summary>
    public List<string> Wrap(string text, float size, float maxWidth)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.Split('\n'))
        {
            string line = "";
            foreach (string word in paragraph.Split(' '))
            {
                string longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Measure(longer, size) > maxWidth)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = longer;
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>Shortens a line with an ellipsis if it does not fit.</summary>
    public string Truncate(string text, float size, float maxWidth)
    {
        if (Measure(text, size) <= maxWidth) return text;
        int length = text.Length;
        while (length > 0 && Measure(text[..length].TrimEnd() + "…", size) > maxWidth) length--;
        return text[..length].TrimEnd() + "…";
    }
}
