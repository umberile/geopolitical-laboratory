namespace GeoLab.Game;

/// <summary>Smooth random variation over a plane, always the same at the same place.</summary>
internal static class Noise
{
    private static readonly byte[] Order = Shuffled();
    private static readonly (float X, float Y)[] Slopes = [.. Enumerable.Range(0, 256).Select(i => (MathF.Cos(MathF.Tau * i / 256), MathF.Sin(MathF.Tau * i / 256)))];

    private static byte[] Shuffled()
    {
        var order = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        new Random(20).Shuffle(order);
        return [.. order, .. order];
    }

    /// <summary>One layer of variation, about -0.7 to 0.7, with features about one unit wide.</summary>
    public static float At(float x, float y)
    {
        float left = MathF.Floor(x), top = MathF.Floor(y);
        int i = (int)left & 255, j = (int)top & 255;
        x -= left;
        y -= top;
        float u = x * x * x * (x * (x * 6 - 15) + 10), v = y * y * y * (y * (y * 6 - 15) + 10);
        int a = Order[i] + j, b = Order[i + 1 & 255] + j;
        float Corner(int at, float dx, float dy)
        {
            var (sx, sy) = Slopes[Order[at & 511]];
            return sx * dx + sy * dy;
        }
        float upper = Corner(a, x, y), lower = Corner(a + 1, x, y - 1);
        upper += (Corner(b, x - 1, y) - upper) * u;
        lower += (Corner(b + 1, x - 1, y - 1) - lower) * u;
        return upper + (lower - upper) * v;
    }

    /// <summary>Several layers, each twice as fine and half as strong as the last.</summary>
    public static float Layers(float x, float y, int count)
    {
        float sum = 0, strength = 1;
        for (int k = 0; k < count; k++, strength *= 0.5f) sum += strength * At(x * (1 << k) + k * 37.3f, y * (1 << k) + k * 17.7f);
        return sum;
    }

    /// <summary>Several layers folded into sharp crests, like mountain ranges. About 0 to 1.</summary>
    public static float Ridges(float x, float y, int count)
    {
        float sum = 0, strength = 0.55f, carry = 1;
        for (int k = 0; k < count; k++, strength *= 0.5f)
        {
            float crest = 1 - Math.Min(1, 1.6f * Math.Abs(At(x * (1 << k) + k * 31.1f, y * (1 << k) + k * 11.9f)));
            crest *= crest;
            sum += strength * crest * carry;
            carry = Math.Clamp(crest * 1.6f, 0, 1); // Detail gathers on the crests, and valleys stay smooth.
        }
        return sum;
    }
}
