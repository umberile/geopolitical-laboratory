using System.Diagnostics;
using GeoLab.Simulation;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Game;

/// <summary>
/// Decides how many simulated hours pass per real second. This is the only link between real time
/// and simulated time, and it only chooses when to step, never what a step does.
/// </summary>
internal sealed class SimulationDriver
{
    private static readonly int[] HoursPerSecond = [2, 6, 24, 96];
    private static readonly TimeSpan UpdateBudget = TimeSpan.FromMilliseconds(10);

    private readonly ScenarioFile _scenario;
    private double _owed;

    public SimulationDriver(ScenarioFile scenario, ulong seed, int hours)
    {
        _scenario = scenario;
        Seed = seed;
        Simulator = new Simulator(scenario, seed);
        Simulator.Run(hours);
    }

    public const int SpeedCount = 4;
    public Simulator Simulator { get; private set; }
    public ulong Seed { get; private set; }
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

    public void Restart(ulong seed)
    {
        Seed = seed;
        Simulator = new Simulator(_scenario, seed);
        Paused = true;
        _owed = 0;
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
            Simulator.Step();
            StepMilliseconds += (Stopwatch.GetElapsedTime(before).TotalMilliseconds - StepMilliseconds) * 0.05;
            _owed -= 1;
            // On a slow machine, run slower than asked instead of freezing the window.
            if (Stopwatch.GetElapsedTime(start) > UpdateBudget) _owed = Math.Min(_owed, 1);
        }
    }
}
