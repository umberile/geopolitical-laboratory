using System.Numerics;
using System.Runtime.InteropServices;
using GeoLab.Engine.Core;
using SDL;
using static SDL.SDL3;

namespace GeoLab.Engine.Graphics;

public enum Align { Left, Center, Right }

/// <summary>
/// Immediate 2D drawing. Every shape becomes triangles in one batch that shares a single texture
/// holding the glyphs and one white pixel. Pictures have textures of their own. Coordinates are logical units; the display scale is
/// applied here, so text is rasterized at its true pixel size and stays sharp.
/// </summary>
public sealed unsafe class Canvas : IDisposable
{
    private const int AtlasSize = 2048;

    private readonly record struct GlyphKey(int Font, int Size, int Codepoint);
    private readonly record struct Glyph(float U0, float V0, float U1, float V1, int Width, int Height, int OffsetX, int OffsetY);

    private readonly SDL_Renderer* _renderer;
    private SDL_Texture* _atlas, _texture;
    private readonly Dictionary<Picture, (nint Texture, long Frame)> _pictures = [];
    private long _frame;
    // The scene that panels of glass blur, at full size and then at half, a quarter and so on.
    private readonly SDL_Texture*[] _scene = new SDL_Texture*[5];
    private (int Width, int Height) _sceneSize;
    private bool _sceneReady, _inScene, _behindGlass;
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
        _texture = _atlas;
    }

    /// <summary>Graphics drivers may discard textures, for example after an update or a remote session.</summary>
    internal void RestoreAtlas()
    {
        SDL_DestroyTexture(_atlas);
        CreateAtlas();
        _texture = _atlas;
        Forget(_ => true);
        ForgetScene();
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
        _behindGlass = false;
        Triangles = 0;
        Forget(drawn => drawn < _frame);
        _frame++;
    }

    /// <summary>Frees the pictures last drawn in the frames given. They come back when drawn again.</summary>
    private void Forget(Func<long, bool> frames)
    {
        foreach (var (picture, (texture, frame)) in _pictures.ToList())
        {
            if (!frames(frame)) continue;
            SDL_DestroyTexture((SDL_Texture*)texture);
            _pictures.Remove(picture);
        }
    }

    /// <summary>Makes the batch use a texture, and returns where the next shape starts in it.</summary>
    private int Start(SDL_Texture* texture)
    {
        if (_texture != texture)
        {
            Flush();
            _texture = texture;
        }
        return _vertices.Count;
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

    public void FillTriangles(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> triangles, Color color)
    {
        int first = Start(_atlas);
        foreach (var p in points) Vertex(p * Scale, color);
        foreach (int i in triangles) _indices.Add(first + i);
    }

    /// <summary>Triangles whose colour blends smoothly between their corners.</summary>
    public void FillTriangles(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> triangles, ReadOnlySpan<Color> colors)
    {
        int first = Start(_atlas);
        for (int i = 0; i < points.Length; i++) Vertex(points[i] * Scale, colors[i]);
        foreach (int i in triangles) _indices.Add(first + i);
    }

    /// <summary>
    /// Cuts triangles out of a picture that is spread over <paramref name="spread"/>. Its colours are
    /// multiplied by the tint.
    /// </summary>
    public void FillTriangles(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> triangles, Picture picture, Rect spread, Color tint)
    {
        var texture = Texture(picture);
        // On hardware that cannot hold it, its average colour has to do.
        var plain = texture == null ? picture.Average : Color.White;
        Spread(points, triangles, texture, spread, new Color(tint.R * plain.R, tint.G * plain.G, tint.B * plain.B, tint.A * plain.A));
    }

    private void Spread(ReadOnlySpan<Vector2> points, ReadOnlySpan<int> triangles, SDL_Texture* texture, Rect spread, Color tint)
    {
        int first = Start(texture);
        var color = new SDL_FColor { r = tint.R, g = tint.G, b = tint.B, a = tint.A };
        foreach (var p in points)
        {
            _vertices.Add(new SDL_Vertex
            {
                position = new SDL_FPoint { x = p.X * Scale, y = p.Y * Scale }, color = color,
                tex_coord = new SDL_FPoint { x = Math.Clamp((p.X - spread.X) / spread.Width, 0, 1), y = Math.Clamp((p.Y - spread.Y) / spread.Height, 0, 1) },
            });
        }
        foreach (int i in triangles) _indices.Add(first + i);
    }

    public void Draw(Picture picture, Rect r) =>
        FillTriangles([new(r.X, r.Y), new(r.Right, r.Y), new(r.Right, r.Bottom), new(r.X, r.Bottom)], [0, 1, 2, 0, 2, 3], picture, r, Color.White);

    private SDL_Texture* Texture(Picture picture)
    {
        bool tried = _pictures.TryGetValue(picture, out var known);
        nint texture = known.Texture;
        if (!tried)
        {
            var made = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, picture.Width, picture.Height);
            if (made == null) Log.Warn($"A picture of {picture.Width} by {picture.Height} could not be made: {SDL_GetError()}");
            else
            {
                SDL_SetTextureBlendMode(made, SDL_BlendMode.SDL_BLENDMODE_BLEND);
                SDL_SetTextureScaleMode(made, SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
                fixed (byte* pixels = picture.Pixels) SDL_UpdateTexture(made, null, (nint)pixels, picture.Width * 4);
            }
            texture = (nint)made;
        }
        _pictures[picture] = (texture, _frame);
        return (SDL_Texture*)texture;
    }

    // ---- Soft shapes ------------------------------------------------------------------------

    /// <summary>A rectangle with round corners, blending from one colour at the top to another at the bottom.</summary>
    public void FillRound(Rect r, float radius, Color top, Color bottom)
    {
        var box = Snapped(r);
        if (box.Width <= 0 || box.Height <= 0) return;
        float feather = 0.5f / Scale;
        var inner = Outline(box.Inset(feather), radius - feather);
        var outer = Outline(new Rect(box.X - feather, box.Y - feather, box.Width + 2 * feather, box.Height + 2 * feather), radius + feather);
        Color At(float y) => top.Mix(bottom, Math.Clamp((y - box.Y) / box.Height, 0, 1));
        int first = Start(_atlas), n = inner.Length;
        Vertex(box.Center * Scale, At(box.Center.Y));
        for (int i = 0; i < n; i++)
        {
            Vertex(inner[i] * Scale, At(inner[i].Y));
            Vertex(outer[i] * Scale, At(inner[i].Y).WithAlpha(0));
        }
        for (int i = 0; i < n; i++)
        {
            int a = first + 1 + i * 2, b = first + 1 + (i + 1) % n * 2;
            _indices.AddRange([first, a, b, a, a + 1, b + 1, a, b + 1, b]);
        }
    }

    public void FillRound(Rect r, float radius, Color color) => FillRound(r, radius, color, color);

    /// <summary>Covers everything outside a rectangle, and fades in from its edges over some distance.</summary>
    public void Frame(Rect r, float fade, Color color)
    {
        var hole = r.Inset(fade);
        float far = Math.Max(Size.X, Size.Y) * 2 + Math.Max(r.Width, r.Height);
        int first = Start(_atlas);
        foreach (var (box, tone) in new[] { (hole, color.WithAlpha(0)), (r, color), (r.Inset(-far), color) })
        {
            foreach (var p in (Vector2[])[new(box.X, box.Y), new(box.Right, box.Y), new(box.Right, box.Bottom), new(box.X, box.Bottom)]) Vertex(p * Scale, tone);
        }
        for (int ring = 0; ring < 2; ring++)
        {
            for (int i = 0; i < 4; i++)
            {
                int a = first + ring * 4 + i, b = first + ring * 4 + (i + 1) % 4;
                _indices.AddRange([a, b, b + 4, a, b + 4, a + 4]);
            }
        }
    }

    // ---- Glass ------------------------------------------------------------------------------

    /// <summary>Starts what will be seen, blurred, through panels of glass. Finish with <see cref="EndScene"/>.</summary>
    public void BeginScene()
    {
        Flush();
        var size = ((int)MathF.Round(Size.X * Scale), (int)MathF.Round(Size.Y * Scale));
        if (size != _sceneSize)
        {
            ForgetScene();
            _sceneReady = true;
            for (int i = 0; i < _scene.Length; i++)
            {
                _scene[i] = SDL_CreateTexture(_renderer, SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888, SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, Math.Max(1, size.Item1 >> i), Math.Max(1, size.Item2 >> i));
                if (_scene[i] == null)
                {
                    _sceneReady = false;
                    continue;
                }
                SDL_SetTextureScaleMode(_scene[i], SDL_ScaleMode.SDL_SCALEMODE_LINEAR);
            }
            _sceneSize = size;
        }
        // Without such pictures the scene goes straight to the window, and glass is plain.
        _inScene = _sceneReady && SDL_SetRenderTarget(_renderer, _scene[0]);
    }

    /// <summary>Shows the scene in the window and prepares its blurred copy.</summary>
    public void EndScene()
    {
        Flush();
        if (!_inScene) return;
        // Halving again and again, and then growing back, spreads every point softly.
        for (int i = 1; i < _scene.Length; i++) Copy(_scene[i - 1], _scene[i]);
        for (int i = _scene.Length - 2; i >= 2; i--) Copy(_scene[i + 1], _scene[i]);
        Copy(_scene[0], null);
        (_inScene, _behindGlass) = (false, true);
    }

    private void Copy(SDL_Texture* from, SDL_Texture* to)
    {
        SDL_SetRenderTarget(_renderer, to);
        SDL_SetTextureBlendMode(from, SDL_BlendMode.SDL_BLENDMODE_NONE);
        SDL_RenderTexture(_renderer, from, null, null);
        SDL_SetTextureBlendMode(from, SDL_BlendMode.SDL_BLENDMODE_BLEND);
    }

    private void ForgetScene()
    {
        for (int i = 0; i < _scene.Length; i++)
        {
            if (_scene[i] != null) SDL_DestroyTexture(_scene[i]);
            _scene[i] = null;
        }
        _sceneSize = default;
    }

    /// <summary>A round-cornered sheet of tinted glass over the scene. A tint that is not clear at all is a plain sheet.</summary>
    public void Glass(Rect r, float radius, Color tint)
    {
        if (_behindGlass)
        {
            var box = Snapped(r);
            var edge = Outline(box, radius);
            var triangles = new int[edge.Length * 3];
            for (int i = 0; i < edge.Length; i++) (triangles[i * 3], triangles[i * 3 + 1], triangles[i * 3 + 2]) = (edge.Length, i, (i + 1) % edge.Length);
            Spread([.. edge, box.Center], triangles, _scene[2], new Rect(0, 0, Size.X, Size.Y), Color.White);
        }
        FillRound(r, radius, tint);
    }

    /// <summary>Glass that grows out of nothing, from the lower edge up or from the upper edge down, to fade out what is on a panel.</summary>
    public void GlassFade(Rect r, Color tint, bool upward)
    {
        FillRound(r, 0, upward ? tint.WithAlpha(0) : tint.WithAlpha(1), upward ? tint.WithAlpha(1) : tint.WithAlpha(0));
        if (!_behindGlass) return;
        ReadOnlySpan<Vector2> corners = [new(r.X, r.Y), new(r.Right, r.Y), new(r.Right, r.Bottom), new(r.X, r.Bottom)];
        Spread(corners, [0, 1, 2, 0, 2, 3], _scene[2], new Rect(0, 0, Size.X, Size.Y), Color.White.WithAlpha(1 - tint.A));
        var vertices = CollectionsMarshal.AsSpan(_vertices)[^4..];
        if (upward) vertices[0].color.a = vertices[1].color.a = 0;
        else vertices[2].color.a = vertices[3].color.a = 0;
    }

    public void StrokeRound(Rect r, float radius, Color color, float width = 1)
    {
        var box = Snapped(r);
        Polyline(Outline(box.Inset(width / 2), radius - width / 2), color, width, closed: true);
    }

    /// <summary>A soft shadow around a rounded rectangle. Nothing is drawn under the rectangle itself.</summary>
    public void Shadow(Rect r, float radius, float reach, Color color)
    {
        const int rings = 5;
        var box = Snapped(r);
        int first = Start(_atlas), n = 0;
        for (int k = 0; k <= rings; k++)
        {
            float t = k / (float)rings, by = reach * t;
            var ring = Outline(new Rect(box.X - by, box.Y - by, box.Width + 2 * by, box.Height + 2 * by), radius + by);
            n = ring.Length;
            foreach (var p in ring) Vertex(p * Scale, color.Fade((1 - t) * (1 - t)));
        }
        for (int k = 0; k < rings; k++)
        {
            for (int i = 0; i < n; i++)
            {
                int a = first + k * n + i, b = first + k * n + (i + 1) % n;
                _indices.AddRange([a, b, b + n, a, b + n, a + n]);
            }
        }
    }

    private Rect Snapped(Rect r)
    {
        float x = Snap(r.X), y = Snap(r.Y);
        return new Rect(x / Scale, y / Scale, (Snap(r.Right) - x) / Scale, (Snap(r.Bottom) - y) / Scale);
    }

    /// <summary>Points around a rounded rectangle. The number does not depend on its size, so outlines can be joined.</summary>
    private static Vector2[] Outline(Rect r, float radius)
    {
        const int steps = 7;
        radius = Math.Clamp(radius, 0, Math.Min(r.Width, r.Height) / 2);
        var points = new Vector2[4 * (steps + 1)];
        for (int corner = 0; corner < 4; corner++)
        {
            var center = new Vector2(corner is 0 or 3 ? r.Right - radius : r.X + radius, corner < 2 ? r.Bottom - radius : r.Y + radius);
            for (int i = 0; i <= steps; i++)
            {
                var (sin, cos) = MathF.SinCos((corner + i / (float)steps) * MathF.PI / 2);
                points[corner * (steps + 1) + i] = center + new Vector2(cos, sin) * radius;
            }
        }
        return points;
    }

    public void FillTriangle(Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        int first = Start(_atlas);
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

        int first = Start(_atlas);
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

    /// <summary>Dashes that run on around the corners of a path.</summary>
    public void DashedPath(ReadOnlySpan<Vector2> points, Color color, float width, float dash, float gap)
    {
        float left = dash;
        bool drawn = true;
        for (int i = 1; i < points.Length; i++)
        {
            float length = Vector2.Distance(points[i - 1], points[i]);
            var step = Direction(points[i - 1], points[i]);
            for (float at = 0; at < length - 0.01f;)
            {
                float to = Math.Min(length, at + left);
                if (drawn) Line(points[i - 1] + step * at, points[i - 1] + step * to, color, width);
                left -= to - at;
                at = to;
                if (left > 0.01f) continue;
                drawn = !drawn;
                left = drawn ? dash : gap;
            }
        }
    }

    public void FillEllipse(Vector2 center, float radiusX, float radiusY, Color color)
    {
        int sides = Sides(Math.Max(radiusX, radiusY));
        int first = Start(_atlas);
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

    private int Sides(float radius) => Math.Clamp((int)(MathF.Sqrt(radius * Scale) * 7), 8, 96);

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

    /// <summary>Text with a soft edge around it, readable on any ground.</summary>
    public float HaloText(Font font, string text, Vector2 at, float size, Color color, Color halo, Align align = Align.Left, float tracking = 0, float reach = 1.4f)
    {
        for (int i = 0; i < 8; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / 8);
            Text(font, text, at + new Vector2(cos, sin) * reach, size, halo, align, tracking);
        }
        return Text(font, text, at, size, color, align, tracking);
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
        KeepVisible();
        if (_indices.Count > 0)
        {
            fixed (SDL_Vertex* vertices = CollectionsMarshal.AsSpan(_vertices))
            fixed (int* indices = CollectionsMarshal.AsSpan(_indices))
            {
                if (!SDL_RenderGeometry(_renderer, _texture, vertices, _vertices.Count, indices, _indices.Count) && !_reportedFailure)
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

    /// <summary>
    /// Drops triangles beyond the edges of the window. Close up, that is most of a map, and passing
    /// them on would cost more than everything that can be seen.
    /// </summary>
    private void KeepVisible()
    {
        var vertices = CollectionsMarshal.AsSpan(_vertices);
        var indices = CollectionsMarshal.AsSpan(_indices);
        float width = Size.X * Scale, height = Size.Y * Scale;
        int kept = 0;
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            SDL_FPoint a = vertices[indices[i]].position, b = vertices[indices[i + 1]].position, c = vertices[indices[i + 2]].position;
            if (a.x < 0 && b.x < 0 && c.x < 0 || a.y < 0 && b.y < 0 && c.y < 0) continue;
            if (a.x > width && b.x > width && c.x > width || a.y > height && b.y > height && c.y > height) continue;
            (indices[kept], indices[kept + 1], indices[kept + 2]) = (indices[i], indices[i + 1], indices[i + 2]);
            kept += 3;
        }
        CollectionsMarshal.SetCount(_indices, kept);
    }

    private void Vertex(Vector2 pixel, Color c) => _vertices.Add(new SDL_Vertex
    {
        position = new SDL_FPoint { x = pixel.X, y = pixel.Y },
        color = new SDL_FColor { r = c.R, g = c.G, b = c.B, a = c.A },
        tex_coord = WhiteTexel,
    });

    private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
    {
        int first = Start(_atlas);
        Vertex(a, ca);
        Vertex(b, cb);
        Vertex(c, cc);
        Vertex(d, cd);
        _indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
    }

    private void Textured(float x0, float y0, float x1, float y1, Glyph g, Color c)
    {
        int first = Start(_atlas);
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

    public void Dispose()
    {
        Forget(_ => true);
        ForgetScene();
        SDL_DestroyTexture(_atlas);
    }
}
