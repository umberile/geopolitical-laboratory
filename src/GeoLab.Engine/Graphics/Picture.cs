namespace GeoLab.Engine.Graphics;

/// <summary>
/// An image made by the program, as red, green, blue and opacity bytes. It must not change once
/// drawn. The canvas keeps it on the graphics card for as long as it is drawn every frame.
/// </summary>
public sealed class Picture
{
    public int Width { get; }
    public int Height { get; }
    internal byte[] Pixels { get; }
    private Color? _average;

    public Picture(int width, int height, byte[] pixels)
    {
        if (pixels.Length != width * height * 4) throw new ArgumentException("A picture needs four bytes for each pixel.");
        (Width, Height, Pixels) = (width, height, pixels);
    }

    internal Color Average => _average ??= Mix();

    private Color Mix()
    {
        Span<double> sum = stackalloc double[4];
        int step = Math.Max(1, Width * Height / 10_000) * 4, count = 0;
        for (int i = 0; i < Pixels.Length; i += step, count++) for (int k = 0; k < 4; k++) sum[k] += Pixels[i + k] / 255.0;
        return new Color((float)(sum[0] / count), (float)(sum[1] / count), (float)(sum[2] / count), (float)(sum[3] / count));
    }
}
