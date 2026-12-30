using System.Buffers.Binary;
using System.Numerics;
using GeoLab.Engine.Core;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Platform;

namespace GeoLab.Engine.Tests;

/// <summary>The parts of the engine that work without a window.</summary>
public class EngineTests
{
    [Fact]
    public void ClockProducesTheSameStepsAtAnyFrameRate()
    {
        int Count(double fps)
        {
            var clock = new FixedStepClock(1.0 / 60);
            int steps = 0;
            for (int i = 0; i < fps * 10; i++) steps += clock.Advance(1 / fps);
            return steps;
        }
        Assert.InRange(Count(30), 599, 600);
        Assert.InRange(Count(144), 599, 600);
        Assert.InRange(Count(47), 599, 600);
    }

    [Fact]
    public void ClockDropsTimeAfterALongStall()
    {
        var clock = new FixedStepClock(1.0 / 60, maxStepsPerFrame: 8);
        Assert.Equal(8, clock.Advance(30));
        Assert.Equal(0, clock.Advance(0.001));
    }

    public static TheoryData<float[]> Shapes =>
    [
        [0, 0, 10, 0, 10, 10, 0, 10],
        [0, 0, 0, 10, 10, 10, 10, 0],
        [0, 0, 10, 0, 10, 10, 5, 3, 0, 10],
        [0, 0, 30, 0, 30, 30, 20, 30, 20, 10, 10, 10, 10, 30, 0, 30],
    ];

    [Theory]
    [MemberData(nameof(Shapes))]
    public void TrianglesCoverThePolygonExactly(float[] flat)
    {
        var ring = Enumerable.Range(0, flat.Length / 2).Select(i => new Vector2(flat[i * 2], flat[i * 2 + 1])).ToArray();
        int[] triangles = Polygon.Triangulate(ring);
        Assert.Equal((ring.Length - 2) * 3, triangles.Length);
        float area = 0;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector2[] t = [ring[triangles[i]], ring[triangles[i + 1]], ring[triangles[i + 2]]];
            area += Math.Abs(Polygon.SignedArea(t));
        }
        Assert.Equal(Math.Abs(Polygon.SignedArea(ring)), area, 3);
    }

    [Fact]
    public void ConcavePolygonsKnowTheirInside()
    {
        Vector2[] ring = [new(0, 0), new(10, 0), new(10, 10), new(5, 3), new(0, 10)];
        Assert.True(Polygon.Contains(ring, new(5, 1)));
        Assert.False(Polygon.Contains(ring, new(5, 8)));
        Assert.False(Polygon.Contains(ring, new(-1, 5)));
    }

    [Fact]
    public void ZoomingKeepsThePointUnderThePointer()
    {
        var camera = new Camera2D { Viewport = new Rect(100, 50, 800, 600), Bounds = new Rect(0, 0, 4000, 3000) };
        camera.Fit();
        var pointer = new Vector2(420, 260);
        var before = camera.ToWorld(pointer);
        camera.ZoomAt(pointer, 2);
        for (int i = 0; i < 300; i++) camera.Update(1 / 60f);
        Assert.True(Vector2.Distance(before, camera.ToWorld(pointer)) < 1);
        Assert.True(Vector2.Distance(pointer, camera.ToScreen(camera.ToWorld(pointer))) < 0.01f);
    }

    [Fact]
    public void ScreenshotsAreValidPngFiles()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test.png");
        PngWriter.Write(path, 3, 2, new byte[18]);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], bytes[..8]);
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)));
        // The end marker's checksum is a published constant.
        Assert.Equal(0xAE426082, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(bytes.Length - 4)));
        File.Delete(path);
    }

    [Fact]
    public void TextIsWrappedAndShortenedToFit()
    {
        var font = new Font(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "assets", "fonts", "IBMPlexSansCondensed-Regular.ttf")));
        const string text = "Attacking power stayed below 75% of the defence for 24 hours.";
        var lines = font.Wrap(text, 15, 120);
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(font.Measure(l, 15) <= 120));
        Assert.Equal(text, string.Join(" ", lines));

        string shortened = font.Truncate(text, 15, 100);
        Assert.EndsWith("…", shortened);
        Assert.True(font.Measure(shortened, 15) <= 100);
        Assert.Equal("Hold", font.Truncate("Hold", 15, 100));
    }

    [Fact]
    public void DraggingKeepsTheMapUnderThePointer()
    {
        var camera = new Camera2D { Viewport = new Rect(0, 0, 800, 600), Bounds = new Rect(0, 0, 4000, 3000) };
        camera.Fit();
        var grabbed = camera.ToWorld(new(400, 300));
        // Far outside the window and back: nothing may be lost on the way.
        foreach (var pointer in new Vector2[] { new(-5000, 300), new(-20, 9000), new(430, 280) }) camera.Hold(grabbed, pointer);
        Assert.True(Vector2.Distance(new(430, 280), camera.ToScreen(grabbed)) < 0.1f);
    }

    [Fact]
    public void ShrinkingTheWindowStillAllowsTheWholeMap()
    {
        var camera = new Camera2D { Viewport = new Rect(0, 0, 2000, 1400), Bounds = new Rect(0, 0, 4000, 3000) };
        camera.Fit();
        camera.Viewport = new Rect(0, 0, 320, 560);
        camera.Resize();
        for (int i = 0; i < 40; i++) camera.ZoomAt(new(160, 280), 0.8f);
        for (int i = 0; i < 300; i++) camera.Update(1 / 60f);
        Assert.True(camera.Zoom * 4000 <= 320);
    }

    [Fact]
    public void PressesLastOneFrameAndHeldKeysPersist()
    {
        var input = new Input();
        input.KeyDown(Key.Space);
        input.Button(MouseButton.Left, true);
        Assert.True(input.Pressed(Key.Space) && input.Clicked(MouseButton.Left));
        input.BeginFrame();
        Assert.True(!input.Pressed(Key.Space) && input.Held(Key.Space));
        Assert.True(!input.Clicked(MouseButton.Left) && input.Down(MouseButton.Left));
        input.Reset(); // The window lost focus.
        Assert.False(input.Held(Key.Space) || input.Down(MouseButton.Left));
    }
}
