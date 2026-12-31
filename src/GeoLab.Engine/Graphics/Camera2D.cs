using System.Numerics;

namespace GeoLab.Engine.Graphics;

/// <summary>A panning, zooming view of a flat world. It eases toward its target.</summary>
public sealed class Camera2D
{
    private Vector2 _targetCenter;
    private float _targetZoom = 1, _fit = 1;

    public Vector2 Center { get; private set; }
    /// <summary>Screen units per world unit.</summary>
    public float Zoom { get; private set; } = 1;
    /// <summary>The part of the screen the view is centred in.</summary>
    public Rect Viewport { get; set; }
    public Rect Bounds { get; set; }
    public float MinZoom { get; set; } = 0.01f;
    public float MaxZoom { get; set; } = 100;
    /// <summary>How much closer the view is than when the bounds just fit.</summary>
    public float Closeness => Zoom / _fit;

    public Vector2 ToScreen(Vector2 world) => (world - Center) * Zoom + Viewport.Center;
    public Vector2 ToWorld(Vector2 screen) => (screen - Viewport.Center) / Zoom + Center;

    /// <summary>Frames the bounds immediately.</summary>
    public void Fit(float margin = 1.0f)
    {
        Zoom = _targetZoom = SetLimits(margin);
        Center = _targetCenter = Bounds.Center;
    }

    /// <summary>Keeps the current view but adapts the zoom range to a new viewport.</summary>
    public void Resize(float margin = 1.0f)
    {
        SetLimits(margin);
        _targetZoom = Math.Clamp(_targetZoom, MinZoom, MaxZoom);
    }

    private float SetLimits(float margin)
    {
        float fit = Math.Min(Viewport.Width / Bounds.Width, Viewport.Height / Bounds.Height) * margin;
        MinZoom = fit * 0.7f;
        MaxZoom = fit * 8;
        _fit = fit;
        return fit;
    }

    public void Pan(Vector2 screenDelta)
    {
        _targetCenter -= screenDelta / Zoom;
        Clamp();
    }

    /// <summary>Dragging: keeps a point of the world under the pointer, without easing.</summary>
    public void Hold(Vector2 world, Vector2 screen)
    {
        _targetZoom = Zoom;
        _targetCenter = world - (screen - Viewport.Center) / Zoom;
        Clamp();
        Center = _targetCenter;
    }

    /// <summary>Zooms so that the world point under the pointer stays there.</summary>
    public void ZoomAt(Vector2 screen, float factor)
    {
        float before = _targetZoom;
        var anchor = (screen - Viewport.Center) / before + _targetCenter;
        _targetZoom = Math.Clamp(before * factor, MinZoom, MaxZoom);
        _targetCenter = anchor - (screen - Viewport.Center) / _targetZoom;
        Clamp();
    }

    public void LookAt(Vector2 world)
    {
        _targetCenter = world;
        Clamp();
    }

    public void Update(float seconds)
    {
        float t = 1 - MathF.Exp(-14 * seconds);
        Zoom += (_targetZoom - Zoom) * t;
        Center += (_targetCenter - Center) * t;
    }

    private void Clamp() => _targetCenter = Vector2.Clamp(_targetCenter, new(Bounds.X, Bounds.Y), new(Bounds.Right, Bounds.Bottom));
}
