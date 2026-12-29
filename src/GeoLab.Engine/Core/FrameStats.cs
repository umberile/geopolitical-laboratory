namespace GeoLab.Engine.Core;

/// <summary>Rolling frame timings for the debug overlay.</summary>
public sealed class FrameStats
{
    private readonly double[] _milliseconds = new double[120];
    private int _count;

    public void Add(double milliseconds) => _milliseconds[_count++ % _milliseconds.Length] = milliseconds;

    public double Average => _count == 0 ? 0 : Recent.Average();
    public double Worst => _count == 0 ? 0 : Recent.Max();
    private IEnumerable<double> Recent => _milliseconds.Take(Math.Min(_count, _milliseconds.Length));
}
