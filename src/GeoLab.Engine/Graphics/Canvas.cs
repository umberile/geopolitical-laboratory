using System.Numerics;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace GeoLab.Engine.Graphics;

public enum Align { Left, Center, Right }

/// <summary>
/// Immediate 2D drawing. Every shape becomes triangles in one batch that shares a single texture
/// holding the glyphs and one white pixel. Coordinates are logical units; the display scale is
/// applied here, so text is rasterized at its true pixel size and stays sharp.
/// </summary>
public sealed unsafe class Canvas : IDisposable
{
    private const int AtlasSize = 2048;

    private readonly record struct GlyphKey(int Font, int Size, int Codepoint);
    private readonly record struct Glyph(float U0, float V0, float U1, float V1, int Width, int Height, int OffsetX, int OffsetY);

    private readonly SDL_Renderer* _renderer;
    private SDL_Texture* _atlas;
    private bool _reportedFailure;
    private readonly Dictionary<GlyphKey, Glyph> _glyphs = [];
    private readonly List<SDL_Vertex> _vertices = [];
    private readonly List<int> _indices = [];
    private readonly Stack<Rect> _clips = [];
    private int _shelfX, _shelfY, _shelfHeight;
    private static readonly SDL_FPoint WhiteTexel = new() { x = 1.5f / AtlasSize, y = 1.5f / AtlasSize };

    internal Canvas(SDL_Renderer* renderer)
    {
        _renderer = renderer;
        CreateAtlas();
    }

    /// <summary>Graphics drivers may discard textures, for example after an update or a remote session.</summary>
    internal void RestoreAtlas()
    {
        SDL_DestroyTexture(_atlas);
        CreateAtlas();
    }

    private void CreateAtlas()
    {
        // Bytes in memory are R, G, B, A on every little-endian machine .NET games run on.
        _atlas = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, AtlasSize, AtlasSize);
        if (_atlas == null) throw new InvalidOperationException($"No glyph texture: {SDL_GetError()}");
        SDL_SetTextureBlendMode(_atlas, SDL_BlendMode.SDL_BLENDMODE_BLEND);
        SDL_SetTextureScaleMode(_atlas, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
        ResetAtlas();
    }

    /// <summary>Physical pixels per logical unit.</summary>
    public float Scale { get; internal set; } = 1;
    public Vector2 Size { get; internal set; }
    public int DrawCalls { get; private set; }
    public int Triangles { get; private set; }

    internal void Begin()
    {
        DrawCalls = 0;
        Triangles = 0;
    }

    public void Clear(Color color)
    {
        SDL_SetRenderDrawColorFloat(_renderer, color.R, color.G, color.B, 1);
        SDL_RenderClear(_renderer);
    }

    // ---- Shapes -----------------------------------------------------------------------------

    public void FillRect(Rect r, Color color)
    {
        // Snapping to whole pixels keeps panel edges crisp.
        float x0 = Snap(r.X), y0 = Snap(r.Y), x1 = Snap(r.Right), y1 = Snap(r.Bottom);
        Quad(new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1), color, color, color, color);
    }

    /// <summary>Always rounds halves up. Rounding to even would make some hairlines vanish.</summary>
    private float Snap(float logical) => MathF.Floor(logical * Scale + 0.5f);

    public void StrokeRect(Rect r, Color color, float width = 1)
    {
        FillRect(new Rect(r.X, r.Y, r.Width, width), color);
        FillRect(new Rect(r.X, r.Bottom - width, r.Width, width), color);
        FillRect(new Rect(r.X, r.Y + width, width, r.Height - 2 * width), color);
        FillRect(new Rect(r.Right - width, r.Y + width, width, r.Height - 2 * width), color);
    }

    public void FillTriangles(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> triangles, Color color)
    {
        int first = _vertices.Count;
        foreach (var p in points) Vertex(p * Scale, color);
        foreach (int i in triangles) _indices.Add(first + i);
    }

    public void FillTriangle(Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        int first = _vertices.Count;
        Vertex(a * Scale, color);
        Vertex(b * Scale, color);
        Vertex(c * Scale, color);
        _indices.AddRange([first, first + 1, first + 2]);
    }

    public void Line(Vector2 a, Vector2 b, Color color, float width = 1) => Polyline([a, b], color, width);

    /// <summary>A smooth line with mitred joints. Edges fade over one pixel instead of showing steps.</summary>
    public void Polyline(ReadOnlySpan<Vector2> points, Color color, float width = 1, bool closed = false)
    {
        int n = points.Length;
        if (n < 2) return;
        float half = Math.Max(width * Scale, 1) / 2;
        if (width * Scale < 1) color = color.Fade(width * Scale);
        float core = Math.Max(0, half - 0.5f), outer = half + 0.5f;
        var clear = color.WithAlpha(0);

        int first = _vertices.Count;
        for (int i = 0; i < n; i++)
        {
            var p = points[i] * Scale;
            var into = i > 0 || closed ? Direction(points[(i + n - 1) % n], points[i]) : default;
            var from = i < n - 1 || closed ? Direction(points[i], points[(i + 1) % n]) : default;
            if (into == default) into = from;
            if (from == default) from = into;
            var normal = new Vector2(-(into.Y + from.Y), into.X + from.X);
            float length = normal.Length();
            normal = length < 0.01f ? new Vector2(-into.Y, into.X) : normal / length;
            // Lengthen the joint so the line keeps its width around corners, within reason.
            float stretch = 1 / Math.Max(0.45f, Vector2.Dot(normal, new Vector2(-into.Y, into.X)));
            normal *= stretch;
            Vertex(p + normal * outer, clear);
            Vertex(p + normal * core, color);
            Vertex(p - normal * core, color);
            Vertex(p - normal * outer, clear);
        }
        int segments = closed ? n : n - 1;
        for (int i = 0; i < segments; i++)
        {
            int a = first + i * 4, b = first + (i + 1) % n * 4;
            for (int k = 0; k < 3; k++) _indices.AddRange([a + k, b + k, b + k + 1, a + k, b + k + 1, a + k + 1]);
        }
    }

    public void DashedLine(Vector2 a, Vector2 b, Color color, float width, float dash, float gap)
    {
        float length = Vector2.Distance(a, b);
        var step = Direction(a, b);
        for (float at = 0; at < length; at += dash + gap) Line(a + step * at, a + step * Math.Min(length, at + dash), color, width);
    }

    public void FillEllipse(Vector2 center, float radiusX, float radiusY, Color color)
    {
        int sides = Sides(Math.Max(radiusX, radiusY));
        int first = _vertices.Count;
        float feather = 0.5f / Scale;
        Vertex(center * Scale, color);
        for (int i = 0; i < sides; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / sides);
            Vertex((center + new Vector2(cos * Math.Max(0, radiusX - feather), sin * Math.Max(0, radiusY - feather))) * Scale, color);
            Vertex((center + new Vector2(cos * (radiusX + feather), sin * (radiusY + feather))) * Scale, color.WithAlpha(0));
        }
        for (int i = 0; i < sides; i++)
        {
            int a = first + 1 + i * 2, b = first + 1 + (i + 1) % sides * 2;
            _indices.AddRange([first, a, b, a, a + 1, b + 1, a, b + 1, b]);
        }
    }

    public void StrokeEllipse(Vector2 center, float radiusX, float radiusY, Color color, float width)
    {
        int sides = Sides(Math.Max(radiusX, radiusY));
        Span<Vector2> points = stackalloc Vector2[sides];
        for (int i = 0; i < sides; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / sides);
            points[i] = center + new Vector2(cos * radiusX, sin * radiusY);
        }
        Polyline(points, color, width, closed: true);
    }

    private int Sides(float radius) => Math.Clamp((int)(MathF.Sqrt(radius * Scale) * 7), 12, 96);

    private static Vector2 Direction(Vector2 a, Vector2 b)
    {
        var d = b - a;
        float length = d.Length();
        return length < 1e-5f ? default : d / length;
    }

    // ---- Text -------------------------------------------------------------------------------

    /// <summary>Draws one line. The position is the top of the line box. Returns the width.</summary>
    public float Text(Font font, string text, Vector2 at, float size, Color color, Align align = Align.Left, float tracking = 0)
    {
        int pixels = Math.Max(4, (int)MathF.Round(size * Scale));
        float width = 0;
        foreach (var rune in text.EnumerateRunes()) width += font.Advance(rune.Value, pixels) + tracking * Scale;
        width -= tracking * Scale;
        float x = MathF.Round(at.X * Scale - (align == Align.Center ? width / 2 : align == Align.Right ? width : 0));
        float baseline = MathF.Round(at.Y * Scale + font.Ascent(pixels));
        foreach (var rune in text.EnumerateRunes())
        {
            var g = GetGlyph(font, pixels, rune.Value);
            if (g.Width > 0)
            {
                float x0 = MathF.Round(x) + g.OffsetX, y0 = baseline + g.OffsetY;
                Textured(x0, y0, x0 + g.Width, y0 + g.Height, g, color);
            }
            x += font.Advance(rune.Value, pixels) + tracking * Scale;
        }
        return width / Scale;
    }

    private Glyph GetGlyph(Font font, int size, int codepoint)
    {
        var key = new GlyphKey(font.Id, size, codepoint);
        if (_glyphs.TryGetValue(key, out var glyph)) return glyph;

        var (coverage, width, height, offsetX, offsetY) = font.Rasterize(codepoint, size);
        if (width == 0) return _glyphs[key] = default;
        if (_shelfX + width + 1 > AtlasSize)
        {
            _shelfX = 1;
            _shelfY += _shelfHeight + 1;
            _shelfHeight = 0;
        }
        if (_shelfY + height + 1 > AtlasSize)
        {
            // Full, which only happens after many zoom levels. Draw what is pending, then start over.
            Flush();
            ResetAtlas();
        }

        var rgba = new byte[width * height * 4];
        for (int i = 0; i < coverage.Length; i++)
        {
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = 255;
            rgba[i * 4 + 3] = coverage[i];
        }
        Upload(rgba, _shelfX, _shelfY, width, height);
        const float unit = 1f / AtlasSize;
        glyph = new Glyph(_shelfX * unit, _shelfY * unit, (_shelfX + width) * unit, (_shelfY + height) * unit, width, height, offsetX, offsetY);
        _shelfX += width + 1;
        _shelfHeight = Math.Max(_shelfHeight, height);
        return _glyphs[key] = glyph;
    }

    private void ResetAtlas()
    {
        _glyphs.Clear();
        Upload(new byte[AtlasSize * AtlasSize * 4], 0, 0, AtlasSize, AtlasSize);
        var white = new byte[4 * 4 * 4];
        Array.Fill(white, (byte)255);
        Upload(white, 0, 0, 4, 4);
        _shelfX = 5;
        _shelfY = 1;
        _shelfHeight = 4;
    }

    private void Upload(byte[] rgba, int x, int y, int width, int height)
    {
        var area = new SDL_Rect { x = x, y = y, w = width, h = height };
        fixed (byte* pixels = rgba) SDL_UpdateTexture(_atlas, &area, (nint)pixels, width * 4);
    }

    // ---- Batching ---------------------------------------------------------------------------

    public void PushClip(Rect r)
    {
        Flush();
        _clips.Push(_clips.TryPeek(out var outer) ? outer.Intersect(r) : r);
        ApplyClip();
    }

    public void PopClip()
    {
        Flush();
        _clips.Pop();
        ApplyClip();
    }

    private void ApplyClip()
    {
        if (!_clips.TryPeek(out var r))
        {
            SDL_SetRenderClipRect(_renderer, null);
            return;
        }
        var area = new SDL_Rect
        {
            x = (int)MathF.Round(r.X * Scale), y = (int)MathF.Round(r.Y * Scale),
            w = (int)MathF.Round(r.Width * Scale), h = (int)MathF.Round(r.Height * Scale),
        };
        SDL_SetRenderClipRect(_renderer, &area);
    }

    public void Flush()
    {
        if (_indices.Count > 0)
        {
            fixed (SDL_Vertex* vertices = CollectionsMarshal.AsSpan(_vertices))
            fixed (int* indices = CollectionsMarshal.AsSpan(_indices))
            {
                if (!SDL_RenderGeometry(_renderer, _atlas, vertices, _vertices.Count, indices, _indices.Count) && !_reportedFailure)
                {
                    _reportedFailure = true;
                    Core.Log.Warn($"Drawing failed: {SDL_GetError()}");
                }
            }
            DrawCalls++;
            Triangles += _indices.Count / 3;
        }
        _vertices.Clear();
        _indices.Clear();
    }

    private void Vertex(Vector2 pixel, Color c) => _vertices.Add(new SDL_Vertex
    {
        position = new SDL_FPoint { x = pixel.X, y = pixel.Y },
        color = new SDL_FColor { r = c.R, g = c.G, b = c.B, a = c.A },
        tex_coord = WhiteTexel,
    });

    private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
    {
        int first = _vertices.Count;
        Vertex(a, ca);
        Vertex(b, cb);
        Vertex(c, cc);
        Vertex(d, cd);
        _indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
    }

    private void Textured(float x0, float y0, float x1, float y1, Glyph g, Color c)
    {
        int first = _vertices.Count;
        var color = new SDL_FColor { r = c.R, g = c.G, b = c.B, a = c.A };
        void Corner(float x, float y, float u, float v) => _vertices.Add(new SDL_Vertex
        {
            position = new SDL_FPoint { x = x, y = y }, color = color, tex_coord = new SDL_FPoint { x = u, y = v },
        });
        Corner(x0, y0, g.U0, g.V0);
        Corner(x1, y0, g.U1, g.V0);
        Corner(x1, y1, g.U1, g.V1);
        Corner(x0, y1, g.U0, g.V1);
        _indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
    }

    public void Dispose() => SDL_DestroyTexture(_atlas);
}
