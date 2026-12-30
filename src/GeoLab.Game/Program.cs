using System.Globalization;
using GeoLab.Engine.Core;
using GeoLab.Engine.Platform;
using GeoLab.Game;
using GeoLab.Simulation.Scenario;

string home = AppContext.BaseDirectory;
Log.Open(Path.Combine(home, "logs", "game.log"));
var options = new StartOptions { ScenarioPath = Path.Combine(home, "scenarios", "test-theater.json") };
try
{
    options = StartOptions.Parse(args, options);
    var scenario = ScenarioLoader.LoadFile(options.ScenarioPath);
    using var window = new GameWindow($"Geopolitical Laboratory: {scenario.Name}", options.Width, options.Height);
    window.Run(new GameApp(window, scenario, options, Path.Combine(home, "assets")));
    return 0;
}
catch (Exception e)
{
    Log.Error(e.ToString());
    if (!options.Unattended) GameWindow.ShowError("Geopolitical Laboratory has stopped",
        Log.FilePath is { } log ? $"{e.Message}\n\nDetails are in {log}" : e.ToString());
    return 1;
}

namespace GeoLab.Game
{
    /// <summary>Command-line options. The screenshot options exist for unattended visual checks.</summary>
    internal sealed record StartOptions
    {
        public required string ScenarioPath { get; init; }
        public ulong Seed { get; init; } = 1;
        public int Width { get; init; } = 1440;
        public int Height { get; init; } = 900;
        /// <summary>Hours to simulate before the first frame.</summary>
        public int Hours { get; init; }
        public string? Select { get; init; }
        public MapLayer Layer { get; init; } = MapLayer.Control;
        public string? ScreenshotPath { get; init; }
        /// <summary>Close by itself after this many frames. Zero means never.</summary>
        public int Frames { get; init; }
        public int Speed { get; init; }

        public bool Unattended => Frames > 0;

        public static StartOptions Parse(string[] args, StartOptions o)
        {
            for (int i = 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length) throw new ArgumentException($"{args[i]} needs a value.");
                string value = args[i + 1];
                int Number(int low, int high) =>
                    int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= low && n <= high
                        ? n : throw new ArgumentException($"{args[i]} must be a whole number from {low} to {high}.");
                o = args[i] switch
                {
                    "--scenario" => o with { ScenarioPath = value },
                    "--seed" => o with { Seed = ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed) ? seed : throw new ArgumentException("--seed must be a whole number.") },
                    "--width" => o with { Width = Number(1024, 16_384) },
                    "--height" => o with { Height = Number(640, 16_384) },
                    "--hours" => o with { Hours = Number(0, 1_000_000) },
                    "--select" => o with { Select = value },
                    "--layer" => o with { Layer = Enum.TryParse(value, ignoreCase: true, out MapLayer layer) && Enum.IsDefined(layer) ? layer : throw new ArgumentException($"There is no map layer '{value}'.") },
                    "--screenshot" => o with { ScreenshotPath = value },
                    "--frames" => o with { Frames = Number(1, 1_000_000) },
                    "--speed" => o with { Speed = Number(0, SimulationDriver.SpeedCount) },
                    _ => throw new ArgumentException($"Unknown option {args[i]}."),
                };
            }
            return o;
        }
    }
}
