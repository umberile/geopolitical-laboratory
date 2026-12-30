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
/// the user did. Only scroll positions, the focused text field and a drag in progress are
/// remembered between frames.
/// </summary>
public sealed class Ui(Theme theme)
{
    private readonly Dictionary<string, float> _scroll = [];
    private readonly List<Rect> _panels = [];
    private readonly Stack<Rect> _views = [];
    private Canvas _canvas = null!;
    private Input _input = null!;
    private string? _tooltip;
    private string? _dragging, _dropped, _focus;
    private bool _focusDrawn;
    private float _draft;
    private string _original = "";

    public Theme Theme { get; } = theme;

    /// <summary>
    /// When false, controls are drawn but ignore the pointer. Used for what lies under a dialog.
    /// </summary>
    public bool Enabled { get; set; } = true;
    /// <summary>True while a text field has focus, so letters must not act as shortcuts.</summary>
    public bool Typing => _focus is not null;

    public void Begin(Canvas canvas, Input input)
    {
        Enabled = true;
        if (!_focusDrawn) _focus = null;
        _focusDrawn = false;
        _canvas = canvas;
        _input = input;
        _tooltip = null;
        _panels.Clear();
        _views.Clear();
        _dropped = null;
        if (!input.Down(MouseButton.Left)) (_dropped, _dragging) = (_dragging, null);
    }

    /// <summary>Draws the tooltip last, above everything else.</summary>
    public void End()
    {
        _input.WantsText = Typing;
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
        Enabled && _dragging is null && r.Contains(_input.Mouse) && (!_views.TryPeek(out var view) || view.Contains(_input.Mouse));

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
    /// True while the pointer is held after being pressed inside <paramref name="grip"/>. The result
    /// is its position along the track, from 0 to 1.
    /// </summary>
    public bool Drag(string id, Rect grip, Rect track, out float share)
    {
        if (Clicks(grip)) _dragging = id;
        share = Math.Clamp((_input.Mouse.X - track.X) / track.Width, 0, 1);
        if (!Enabled && _dragging == id) _dragging = null; // A dialog opened over it.
        return _dragging == id;
    }

    /// <summary>
    /// A meter that can be dragged. <paramref name="share"/> follows the pointer during the drag, and
    /// the result is true once, when it is let go.
    /// </summary>
    public bool Slider(string id, Rect r, ref float share, Color color)
    {
        var grip = r.Inset(-4, -7);
        bool active = Drag(id, grip, r, out float now), done = _dropped == id;
        if (active) _draft = now;
        if (active || done) share = _draft;
        Meter(r, share, color);
        float x = r.X + r.Width * Math.Clamp(share, 0, 1);
        _canvas.FillRect(new Rect(x - 2, r.Y - 4, 4, r.Height + 8), active || Hovers(grip) ? Theme.Accent : Theme.Ink);
        return done;
    }

    /// <summary>
    /// One line of editable text. Returns true when the player presses Enter in it. Escape puts back
    /// what was there before.
    /// </summary>
    public bool TextField(string id, Rect r, ref string text, int limit, string hint = "", float size = 15)
    {
        if (Enabled && _input.Clicked(MouseButton.Left))
        {
            if (Hovers(r))
            {
                if (_focus != id) _original = text;
                _focus = id;
            }
            else if (_focus == id) _focus = null;
        }
        bool focused = _focus == id, entered = false;
        if (focused)
        {
            _focusDrawn = true;
            foreach (var rune in _input.Typed.EnumerateRunes())
            {
                if (rune.Value == '\b')
                {
                    // Remove a whole character, even one stored as two units.
                    if (text.Length > 0) text = text[..^(text.Length > 1 && char.IsLowSurrogate(text[^1]) ? 2 : 1)];
                }
                else if (!System.Text.Rune.IsControl(rune) && text.Length + rune.Utf16SequenceLength <= limit) text += rune;
            }
            entered = _input.Pressed(Key.Enter);
            if (_input.Pressed(Key.Escape)) text = _original;
            if (entered || _input.Pressed(Key.Escape)) _focus = null;
        }
        _canvas.FillRect(r, Theme.Raised);
        _canvas.StrokeRect(r, focused ? Theme.Accent : Theme.Edge);
        float y = r.Center.Y - Theme.Text.LineHeight(size) / 2;
        _canvas.PushClip(r.Inset(6, 0));
        float width = Theme.Text.Measure(text, size);
        // Keep the end in view, since that is where typing happens.
        float x = r.X + 9 - Math.Max(0, width - (r.Width - 22));
        if (text.Length > 0) _canvas.Text(Theme.Text, text, new(x, y), size, Theme.Ink);
        else if (!focused) _canvas.Text(Theme.Text, hint, new(x, y), size, Theme.Muted);
        if (focused) _canvas.FillRect(new Rect(x + width + 1, r.Y + 6, 1.5f, r.Height - 12), Theme.Accent);
        _canvas.PopClip();
        return entered;
    }

    /// <summary>Forgets scrolling, focus and drags, for a screen that has nothing to do with the last one.</summary>
    public void Reset()
    {
        _scroll.Clear();
        _focus = _dragging = _dropped = null;
    }

    /// <summary>Dims everything drawn so far and keeps the pointer from the map, ready for a dialog.</summary>
    public void Dim()
    {
        var all = new Rect(0, 0, _canvas.Size.X, _canvas.Size.Y);
        _canvas.FillRect(all, Color.Black.WithAlpha(0.55f));
        _panels.Add(all);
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
        if (Enabled && _dragging is null && view.Contains(_input.Mouse)) offset -= _input.Wheel * 48;

        if (limit > 0)
        {
            var track = new Rect(view.Right - 5, view.Y, 5, view.Height);
            float length = Math.Max(24, view.Height * view.Height / contentHeight);
            if (Enabled && track.Contains(_input.Mouse) && _input.Clicked(MouseButton.Left)) _dragging = id;
            if (!Enabled && _dragging == id) _dragging = null;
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
