using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Platform;

namespace GeoLab.Engine.Interface;

/// <summary>Colours and type shared by every control.</summary>
public sealed record Theme
{
    public required Font Text { get; init; }
    public required Font Strong { get; init; }
    public required Color Panel { get; init; }
    /// <summary>Controls and chosen rows on a panel.</summary>
    public required Color Raised { get; init; }
    public required Color Edge { get; init; }
    public required Color Ink { get; init; }
    public required Color Muted { get; init; }
    public required Color Accent { get; init; }
    /// <summary>Text on the accent colour.</summary>
    public required Color OnAccent { get; init; }
    /// <summary>The shadow under panels, and what dims the screen behind a dialog.</summary>
    public required Color Shade { get; init; }
    /// <summary>How round the corners of panels and of controls are.</summary>
    public float PanelRadius { get; init; } = 12;
    public float ControlRadius { get; init; } = 7;
}

/// <summary>
/// Immediate-mode controls: each frame the game states what is on screen, and calls return what
/// the user did. Only scroll positions, the focused text field and a drag in progress are
/// remembered between frames.
/// </summary>
public sealed class Ui(Theme theme)
{
    private readonly Dictionary<string, float> _scroll = [], _heights = [];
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
        Card(box, Theme.Raised, 9);
        for (int i = 0; i < lines.Count; i++) _canvas.Text(Theme.Text, lines[i], new(x + 10, y + 6 + i * line), size, Theme.Ink);
    }

    /// <summary>True while the pointer is over a panel, so the map beneath should ignore it.</summary>
    public bool PointerTaken => _dragging is not null || _panels.Exists(p => p.Contains(_input.Mouse));

    public void Panel(Rect r)
    {
        _panels.Add(r);
        _canvas.Shadow(r, Theme.PanelRadius, 14, Theme.Shade);
        _canvas.Glass(r, Theme.PanelRadius, Theme.Panel);
        _canvas.StrokeRound(r, Theme.PanelRadius, Theme.Ink.WithAlpha(0.16f));
    }

    /// <summary>A floating sheet with round corners, a soft shadow and a faint bright rim.</summary>
    public void Card(Rect r, Color color, float radius)
    {
        _canvas.Shadow(r, radius, 14, Theme.Shade);
        _canvas.FillRound(r, radius, color);
        _canvas.StrokeRound(r, radius, Theme.Ink.WithAlpha(0.13f));
    }

    /// <summary>A sunken track that joins neighbouring buttons into one control.</summary>
    public void Group(Rect r) => _canvas.FillRound(r, Theme.ControlRadius + 2, Theme.Shade);

    /// <summary>The ground of a row in a list: chosen, under the pointer, or as given.</summary>
    public void RowGround(Rect r, bool chosen = false, float rest = 0)
    {
        if (chosen)
        {
            _canvas.FillRound(r, Theme.ControlRadius, Theme.Raised.Mix(Theme.Accent, 0.08f));
            _canvas.StrokeRound(r, Theme.ControlRadius, Theme.Accent.WithAlpha(0.8f));
        }
        else if (Hovers(r)) _canvas.FillRound(r, Theme.ControlRadius, Theme.Raised);
        else if (rest > 0) _canvas.FillRound(r, Theme.ControlRadius, Theme.Raised.WithAlpha(rest));
    }

    public bool Hovers(Rect r) =>
        Enabled && _dragging is null && r.Contains(_input.Mouse) && (!_views.TryPeek(out var view) || view.Contains(_input.Mouse));

    public bool Clicks(Rect r) => Hovers(r) && _input.Clicked(MouseButton.Left);

    public void Tooltip(Rect r, string text)
    {
        if (Hovers(r)) _tooltip = text;
    }

    /// <summary>A tooltip for whatever is under the pointer, unless a control has one.</summary>
    public void Hint(string text) => _tooltip = text;

    /// <param name="grouped">Part of a <see cref="Group"/>, so it has no ground of its own at rest.</param>
    public bool Button(Rect r, string label, bool active = false, string? tooltip = null, float size = 15, bool grouped = false)
    {
        bool hover = Hovers(r);
        if (active) _canvas.FillRound(r, Theme.ControlRadius, hover ? Theme.Accent.Mix(Theme.Ink, 0.25f) : Theme.Accent);
        else if (hover) _canvas.FillRound(r, Theme.ControlRadius, Theme.Edge);
        else if (!grouped) _canvas.FillRound(r, Theme.ControlRadius, Theme.Raised);
        var ink = active ? Theme.OnAccent : grouped && !hover ? Theme.Muted : Theme.Ink;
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
        float radius = r.Height / 2, width = r.Width * Math.Clamp(share, 0, 1);
        _canvas.FillRound(r, radius, Theme.Ink.WithAlpha(0.13f));
        if (width > 0.5f) _canvas.FillRound(r with { Width = Math.Max(width, r.Height) }, radius, color);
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
        Knob(new(x, r.Center.Y), active || Hovers(grip));
        return done;
    }

    /// <summary>The round handle of something that can be dragged along a line.</summary>
    public void Knob(Vector2 at, bool lively)
    {
        _canvas.FillEllipse(at + new Vector2(0, 1), 8.5f, 8.5f, Theme.Shade);
        _canvas.FillEllipse(at, 7, 7, lively ? Theme.Accent : Theme.Ink);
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
        _canvas.FillRound(r, Theme.ControlRadius, Theme.Shade);
        _canvas.StrokeRound(r, Theme.ControlRadius, focused ? Theme.Accent : Theme.Edge, focused ? 1.5f : 1);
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
        _heights.Clear();
        _focus = _dragging = _dropped = null;
    }

    /// <summary>Dims everything drawn so far and keeps the pointer from the map, ready for a dialog.</summary>
    public void Dim()
    {
        var all = new Rect(0, 0, _canvas.Size.X, _canvas.Size.Y);
        _canvas.FillRect(all, Theme.Shade.WithAlpha(0.6f));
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
            _canvas.FillRound(new Rect(track.X, view.Y + offset / limit * (view.Height - length), 4, length), 2, Theme.Muted.WithAlpha(0.45f));
        }
        _scroll[id] = offset = Math.Clamp(offset, 0, limit);
        _heights[id] = contentHeight;
        // Where there is more to see, the list fades out instead of being cut.
        const float fade = 26;
        var strip = new Rect(view.X, view.Y, view.Width - 6, fade);
        if (offset > 1) _canvas.GlassFade(strip, Theme.Panel, upward: false);
        if (limit - offset > 1) _canvas.GlassFade(strip with { Y = view.Bottom - fade }, Theme.Panel, upward: true);
        _canvas.PopClip();
    }

    public void ResetScroll(string id) => _scroll.Remove(id);

    /// <summary>How high the content of a scrolling area was when it was last drawn, so that a panel can be made to fit.</summary>
    public float ContentHeight(string id) => _heights.GetValueOrDefault(id, float.MaxValue);

    /// <summary>Keeps scrolled content still when something is inserted above it.</summary>
    public void ShiftScroll(string id, float by)
    {
        if (_scroll.TryGetValue(id, out float offset) && offset > 0) _scroll[id] = offset + by;
    }
}
