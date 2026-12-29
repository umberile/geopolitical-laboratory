namespace GeoLab.Engine.Core;

/// <summary>
/// Turns irregular frame times into a whole number of equal updates. After a long stall it drops
/// the backlog instead of trying to catch up forever.
/// </summary>
public sealed class FixedStepClock(double stepSeconds, int maxStepsPerFrame = 8)
{
    private double _accumulated;

    public double StepSeconds { get; } = stepSeconds;

    /// <summary>How far the present lies between the last update and the next, from 0 to 1.</summary>
    public double Alpha => _accumulated / StepSeconds;

    public int Advance(double elapsedSeconds)
    {
        _accumulated += Math.Max(0, elapsedSeconds);
        int steps = (int)(_accumulated / StepSeconds);
        if (steps > maxStepsPerFrame)
        {
            _accumulated = 0;
            return maxStepsPerFrame;
        }
        _accumulated -= steps * StepSeconds;
        return steps;
    }
}
