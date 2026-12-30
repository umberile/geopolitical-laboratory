using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Platform;

namespace GeoLab.Engine.Interface;

/// <summary>Colours and type shared by every control.</summary>
public sealed record Theme
{
    public required Font Text { get; init; }
    public required Font Strong { get; init; }
    public Color Panel { get; init; } = Color.Parse("#12191F").WithAlpha(0.95f);
    public Color Raised { get; init; } = Color.Parse("#1D272E");
    public Color Edge { get; init; } = Color.Parse("#34424B");
    public Color Ink { get; init; } = Color.Parse("#E6E1D3");
    public Color Muted { get; init; } = Color.Parse("#93A0A6");
    public Color Accent { get; init; } = Color.Parse("#E0A83C");
}

/// <summary>
/// Immediate-mode controls: each frame the game states what is on screen, and calls return what
/// the user did. Only scroll positions are remembered between frames.
/// </summary>
public sealed class Ui(Theme theme)
{
    private readonly Dictionary<string, float> _scroll = [];
    private readonly List<Rect> _panels = [];
    private readonly Stack<Rect> _views = [];
    private Canvas _canvas = null!;
    private Input _input = null!;
    private string? _tooltip;
    private string? _dragging;

    public Theme Theme { get; } = theme;

    public void Begin(Canvas canvas, Input input)
    {
        _canvas = canvas;
        _input = input;
        _tooltip = null;
        _panels.Clear();
        _views.Clear();
        if (!input.Down(MouseButton.Left)) _dragging = null;
    }

    /// <summary>Draws the tooltip last, above everything else.</summary>
    public void End()
    {
        if (_tooltip is null) return;
        const float size = 14;
        var lines = Theme.Text.Wrap(_tooltip, size, 300);
        float width = lines.Max(l => Theme.Text.Measure(l, size)) + 20, line = 18, height = lines.Count * line + 12;
        float x = Math.Min(_input.Mouse.X + 14, _canvas.Size.X - width - 6), y = _input.Mouse.Y + 18;
        if (y + height > _canvas.Size.Y - 6) y = _input.Mouse.Y - height - 8;
        var box = new Rect(x, y, width, height);
        _canvas.FillRect(box, Theme.Raised);
        _canvas.StrokeRect(box, Theme.Edge);
        for (int i = 0; i < lines.Count; i++) _canvas.Text(Theme.Text, lines[i], new(x + 10, y + 6 + i * line), size, Theme.Ink);
    }

    /// <summary>True while the pointer is over a panel, so the map beneath should ignore it.</summary>
    public bool PointerTaken => _dragging is not null || _panels.Exists(p => p.Contains(_input.Mouse));

    public void Panel(Rect r)
    {
        _panels.Add(r);
        _canvas.FillRect(r, Theme.Panel);
        _canvas.StrokeRect(r, Theme.Edge);
    }

    public bool Hovers(Rect r) =>
        _dragging is null && r.Contains(_input.Mouse) && (!_views.TryPeek(out var view) || view.Contains(_input.Mouse));

    public bool Clicks(Rect r) => Hovers(r) && _input.Clicked(MouseButton.Left);

    public void Tooltip(Rect r, string text)
    {
        if (Hovers(r)) _tooltip = text;
    }

    public bool Button(Rect r, string label, bool active = false, string? tooltip = null, float size = 15)
    {
        bool hover = Hovers(r);
        if (active) _canvas.FillRect(r, Theme.Accent);
        else if (hover) _canvas.FillRect(r, Theme.Edge);
        else _canvas.FillRect(r, Theme.Raised);
        var ink = active ? Theme.Panel.WithAlpha(1) : Theme.Ink;
        var font = active ? Theme.Strong : Theme.Text;
        _canvas.Text(font, label, new(r.Center.X, r.Center.Y - font.LineHeight(size) / 2), size, ink, Align.Center);
        if (tooltip is not null) Tooltip(r, tooltip);
        return hover && _input.Clicked(MouseButton.Left);
    }

    /// <summary>Text that reacts to clicks, for links between related things.</summary>
    public bool Link(Vector2 at, string text, float size, Color color, float maxWidth)
    {
        string shown = Theme.Text.Truncate(text, size, maxWidth);
        var r = new Rect(at.X, at.Y, Theme.Text.Measure(shown, size), Theme.Text.LineHeight(size));
        bool hover = Hovers(r);
        _canvas.Text(Theme.Text, shown, at, size, hover ? Theme.Accent : color);
        _canvas.FillRect(new Rect(r.X, r.Bottom - 2, r.Width, 1), (hover ? Theme.Accent : color).Fade(0.45f));
        return hover && _input.Clicked(MouseButton.Left);
    }

    /// <summary>A horizontal bar showing a share of a whole, from 0 to 1.</summary>
    public void Meter(Rect r, float share, Color color)
    {
        _canvas.FillRect(r, Theme.Raised);
        _canvas.FillRect(r with { Width = r.Width * Math.Clamp(share, 0, 1) }, color);
    }

    /// <summary>
    /// Starts a clipped, scrolling area and returns the top of its content. Finish with
    /// <see cref="EndScroll"/>, passing the same id and the content's full height.
    /// </summary>
    public float BeginScroll(string id, Rect view)
    {
        _canvas.PushClip(view);
        _views.Push(view);
        return view.Y - _scroll.GetValueOrDefault(id);
    }

    public void EndScroll(string id, float contentHeight)
    {
        var view = _views.Pop();
        float limit = Math.Max(0, contentHeight - view.Height);
        float offset = _scroll.GetValueOrDefault(id);
        if (_dragging is null && view.Contains(_input.Mouse)) offset -= _input.Wheel * 48;

        if (limit > 0)
        {
            var track = new Rect(view.Right - 5, view.Y, 5, view.Height);
            float length = Math.Max(24, view.Height * view.Height / contentHeight);
            if (track.Contains(_input.Mouse) && _input.Clicked(MouseButton.Left)) _dragging = id;
            if (_dragging == id) offset = (_input.Mouse.Y - view.Y - length / 2) / (view.Height - length) * limit;
            offset = Math.Clamp(offset, 0, limit);
            _canvas.FillRect(new Rect(track.X + 1, view.Y + offset / limit * (view.Height - length), 3, length), Theme.Edge.Mix(Theme.Muted, 0.4f));
        }
        _scroll[id] = Math.Clamp(offset, 0, limit);
        _canvas.PopClip();
    }

    public void ResetScroll(string id) => _scroll.Remove(id);

    /// <summary>Keeps scrolled content still when something is inserted above it.</summary>
    public void ShiftScroll(string id, float by)
    {
        if (_scroll.TryGetValue(id, out float offset) && offset > 0) _scroll[id] = offset + by;
    }
}
