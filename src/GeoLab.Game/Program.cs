using System.Globalization;
using System.Reflection;
using GeoLab.Engine.Core;
using GeoLab.Engine.Platform;
using GeoLab.Game;
using GeoLab.Simulation;

string home = AppContext.BaseDirectory;
string person = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name = Environment.UserName;
Log.Hide(person, "(user folder)");
foreach (char slash in "\\/") Log.Hide($"{slash}{name}{slash}", $"{slash}(user){slash}");
Log.Open("GeopoliticalLaboratory log", home, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Geopolitical Laboratory"));
Log.Info($"Geopolitical Laboratory {Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}, simulation {Simulator.Version}, {DateTime.Now:yyyy-MM-dd}");
Log.Info($"Running in {home}");
AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error($"Stopped by a fault: {e.ExceptionObject}");
TaskScheduler.UnobservedTaskException += (_, e) => Log.Error($"A fault in the background: {e.Exception}");
var options = new StartOptions();
GameApp? game = null;
try
{
    options = StartOptions.Parse(args, options);
    // The development scripts point saves at the project folder, so that a clean build cannot remove them.
    string saves = Environment.GetEnvironmentVariable("GEOLAB_SAVES") is { Length: > 0 } folder ? folder : Path.Combine(home, "saves");
    using var window = new GameWindow("Geopolitical Laboratory", options.Width, options.Height);
    game = new GameApp(window, options, new Library(Path.Combine(home, "scenarios"), saves));
    window.Run(game);
    Log.Close();
    return 0;
}
catch (Exception e)
{
    Log.Error(e.ToString());
    string rescued = game?.Rescue() is { Length: > 0 } told ? "\n\n" + told : "";
    if (!options.Unattended) GameWindow.ShowError("Geopolitical Laboratory has stopped",
        Log.FilePath is { } log ? $"{e.Message}{rescued}\n\nDetails are in {log}" : e + rescued);
    return 1;
}

namespace GeoLab.Game
{
    /// <summary>Command-line options. The screenshot options exist for unattended visual checks.</summary>
    internal sealed record StartOptions
    {
        /// <summary>Starts this scenario at once instead of showing the main menu.</summary>
        public string? ScenarioPath { get; init; }
        /// <summary>Opens this save at once instead of showing the main menu.</summary>
        public string? SavePath { get; init; }
        public ulong Seed { get; init; } = 1;
        public int Width { get; init; } = 1440;
        public int Height { get; init; } = 900;
        /// <summary>Hours to simulate before the first frame.</summary>
        public int Hours { get; init; }
        public string? Select { get; init; }
        /// <summary>How many times closer than the whole map to start. What is selected is put in the middle.</summary>
        public int Zoom { get; init; } = 1;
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
                    "--open" => o with { SavePath = value },
                    "--seed" => o with { Seed = ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed) ? seed : throw new ArgumentException("--seed must be a whole number.") },
                    "--width" => o with { Width = Number(1024, 16_384) },
                    "--height" => o with { Height = Number(640, 16_384) },
                    "--hours" => o with { Hours = Number(0, 1_000_000) },
                    "--select" => o with { Select = value },
                    "--zoom" => o with { Zoom = Number(1, 8) },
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
