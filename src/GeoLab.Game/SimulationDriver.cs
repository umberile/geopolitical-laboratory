using System.Diagnostics;
using GeoLab.Simulation;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>
/// Decides how many simulated hours pass per real second. This is the only link between real time
/// and simulated time, and it only chooses when to step, never what a step does.
/// </summary>
internal sealed class SimulationDriver(Experiment experiment)
{
    private static readonly int[] HoursPerSecond = [2, 6, 24, 96];
    private static readonly TimeSpan UpdateBudget = TimeSpan.FromMilliseconds(10);

    private double _owed, _spent, _worst;
    private int _steps;

    public const int SpeedCount = 4;
    public Experiment Experiment { get; } = experiment;
    public Simulator Simulator => Experiment.Simulator;
    public bool Paused { get; set; } = true;
    /// <summary>From 1 to <see cref="SpeedCount"/>.</summary>
    public int Speed { get; private set; } = 2;
    public double StepMilliseconds { get; private set; }

    public static string Describe(int speed) => HoursPerSecond[speed - 1] switch
    {
        >= 24 and var h => h == 24 ? "1 day per second" : $"{h / 24} days per second",
        var h => $"{h} hours per second",
    };

    public void SetSpeed(int speed)
    {
        Speed = Math.Clamp(speed, 1, SpeedCount);
        Paused = false;
    }

    /// <summary>Describes the hours simulated since the last call.</summary>
    public string TakeTimings()
    {
        string text = _steps == 0 ? "No hours simulated" : $"{_steps} hours simulated, {_spent / _steps:F2} ms each, worst {_worst:F0} ms";
        (_steps, _spent, _worst) = (0, 0, 0);
        return $"{text}. Speed {Speed}{(Paused ? ", paused" : "")}";
    }

    public void Update(float seconds)
    {
        if (Paused)
        {
            _owed = 0;
            return;
        }
        _owed += seconds * HoursPerSecond[Speed - 1];
        long start = Stopwatch.GetTimestamp();
        while (_owed >= 1)
        {
            long before = Stopwatch.GetTimestamp();
            Experiment.Step();
            double took = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
            StepMilliseconds += (took - StepMilliseconds) * 0.05;
            (_steps, _spent, _worst) = (_steps + 1, _spent + took, Math.Max(_worst, took));
            _owed -= 1;
            // On a slow machine, run slower than asked instead of freezing the window.
            if (Stopwatch.GetElapsedTime(start) > UpdateBudget) _owed = Math.Min(_owed, 1);
        }
    }
}
