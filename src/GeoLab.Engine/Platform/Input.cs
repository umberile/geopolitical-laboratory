using System.Numerics;

namespace GeoLab.Engine.Platform;

public enum Key
{
    Unknown, Space, Escape, Enter, Tab, Left, Right, Up, Down, Home, PageUp, PageDown, Plus, Minus,
    A, D, S, W, R, N1, N2, N3, N4, N5, F3, F11, F12,
}

public enum MouseButton { Left, Middle, Right }

/// <summary>Keyboard and mouse as seen by one frame. Positions are logical units.</summary>
public sealed class Input
{
    private readonly HashSet<Key> _held = [];
    private readonly HashSet<Key> _pressed = [];
    private readonly bool[] _down = new bool[3];
    private readonly bool[] _clicked = new bool[3];
    private readonly bool[] _released = new bool[3];

    public Vector2 Mouse { get; private set; } = new(-1, -1);
    public Vector2 MouseDelta { get; private set; }
    public float Wheel { get; private set; }

    public bool Held(Key key) => _held.Contains(key);
    /// <summary>True on the frame the key goes down. Automatic repeats do not count.</summary>
    public bool Pressed(Key key) => _pressed.Contains(key);
    public bool Down(MouseButton button) => _down[(int)button];
    public bool Clicked(MouseButton button) => _clicked[(int)button];
    public bool Released(MouseButton button) => _released[(int)button];

    internal void BeginFrame()
    {
        _pressed.Clear();
        Array.Clear(_clicked);
        Array.Clear(_released);
        MouseDelta = default;
        Wheel = 0;
    }

    internal void KeyDown(Key key)
    {
        if (key != Key.Unknown && _held.Add(key)) _pressed.Add(key);
    }

    internal void KeyUp(Key key) => _held.Remove(key);

    internal void MoveTo(Vector2 position)
    {
        if (Mouse.X >= 0) MouseDelta += position - Mouse;
        Mouse = position;
    }

    internal void Button(MouseButton button, bool down)
    {
        _down[(int)button] = down;
        (down ? _clicked : _released)[(int)button] = true;
    }

    internal void Scroll(float amount) => Wheel += amount;

    /// <summary>Forgets held keys, so none stick when the window loses focus.</summary>
    internal void Reset()
    {
        _held.Clear();
        Array.Clear(_down);
    }
}
