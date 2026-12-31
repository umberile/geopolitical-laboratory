namespace GeoLab.Engine.Core;

/// <summary>Collects frame times and sums them up in a line for the log, about once a minute.</summary>
public sealed class FrameLog
{
    private const double Long = 250;
    private const int LongReported = 5;

    private readonly List<double> _between = [], _work = [];
    private double _seconds;
    private int _long;

    /// <summary>True once there is a minute to report.</summary>
    public bool Due => _seconds >= 60;

    /// <summary>
    /// Takes the time since the last frame and how much of it was spent working, both in milliseconds.
    /// Returns a remark if the wait was long enough to notice, but only for the first few in a minute.
    /// </summary>
    public string? Add(double between, double work)
    {
        _between.Add(between);
        _work.Add(work);
        _seconds += between / 1000;
        return between >= Long && ++_long <= LongReported ? $"A frame took {between:F0} ms, {work:F0} ms of it in the game." : null;
    }

    /// <summary>Describes the frames so far and starts again.</summary>
    public string Take()
    {
        if (_between.Count == 0) return "No frames.";
        _between.Sort();
        _work.Sort();
        string text = $"{_between.Count} frames in {_seconds:F0} s, {_between.Count / Math.Max(0.001, _seconds):F0} a second. "
            + $"Between frames: middle {At(_between, 0.5):F1} ms, slowest 1% {At(_between, 0.99):F1} ms, worst {_between[^1]:F0} ms, {_between.Count(t => t > 50)} over 50 ms. "
            + $"Work per frame: middle {At(_work, 0.5):F1} ms, slowest 1% {At(_work, 0.99):F1} ms, worst {_work[^1]:F0} ms.";
        _between.Clear();
        _work.Clear();
        (_seconds, _long) = (0, 0);
        return text;
    }

    private static double At(List<double> sorted, double share) => sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * share))];
}
