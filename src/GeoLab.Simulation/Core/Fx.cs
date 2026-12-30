using System.Globalization;

namespace GeoLab.Simulation.Core;

/// <summary>
/// Integer fixed-point helpers. The simulation never uses float or double, so results cannot
/// depend on the CPU, compiler or operating system. Fractions are basis points: 10,000 = 100%.
/// </summary>
public static class Fx
{
    public const int One = 10_000;

    public static long Mul(long value, long bps) => value * bps / One;

    public static int Clamp(long value, int low = 0, int high = One) =>
        value < low ? low : value > high ? high : (int)value;

    /// <summary>a / b in basis points, saturating when b is zero.</summary>
    public static int Ratio(long a, long b)
    {
        const int max = 1_000_000;
        if (b <= 0) return a > 0 ? max : One;
        return (int)Math.Min(a * One / b, max);
    }

    public static int Lerp(int low, int high, int t) => low + (int)((long)(high - low) * t / One);

    /// <summary>The largest whole number whose square is no larger than the value.</summary>
    public static long Sqrt(long value)
    {
        if (value < 2) return Math.Max(0, value);
        long x = value, next = (x + 1) / 2;
        while (next < x) (x, next) = (next, (next + value / next) / 2);
        return x;
    }

    /// <summary>Moves a value a share of the way toward another, and always at least one step.</summary>
    public static int Toward(int value, int goal, int share)
    {
        int gap = goal - value;
        return gap == 0 ? value : value + Math.Sign(gap) * Math.Min(Math.Abs(gap), (int)Math.Max(1, Mul(Math.Abs(gap), share)));
    }

    public static string Percent(int bps) => $"{(bps + (bps >= 0 ? 50 : -50)) / 100}%";

    /// <summary>Digits grouped the same way on every computer. Event text is part of the replay hash.</summary>
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Formats a basis-point ratio as "1.4".</summary>
    public static string Times(int bps)
    {
        int tenths = (bps + 500) / 1000;
        return $"{tenths / 10}.{tenths % 10}";
    }
}
