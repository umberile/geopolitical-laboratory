using System.Diagnostics;
using System.Numerics;
using GeoLab.Engine.Core;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Engine.Platform;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>Moves between the main menu and a running simulation, and handles what both share.</summary>
internal sealed class GameApp : IGame
{
    private readonly GameWindow _window;
    private readonly StartOptions _options;
    private readonly Library _library;
    private readonly Ui _ui;
    private MainMenu? _menu;
    private Session? _session;
    /// <summary>A simulation that starts as soon as its land is painted.</summary>
    private (Experiment Experiment, SaveEntry? Source, Task<Landscape> Land, long Since)? _opening;
    private string _notice = "";
    private float _noticeSeconds;

    public GameApp(GameWindow window, StartOptions options, Library library)
    {
        _window = window;
        _options = options;
        _library = library;
        _ui = new Ui(Look.Theme(BuiltIn.Font("IBMPlexSansCondensed-Regular.ttf"), BuiltIn.Font("IBMPlexSansCondensed-SemiBold.ttf")));
        if (options.SavePath is { } save) Begin(SaveFile.Read(save), library.Describe(save));
        else if (options.ScenarioPath is { } scenario) Begin(new Experiment(ScenarioLoader.LoadFile(scenario), options.Seed), null);
        else _menu = new MainMenu(_ui, library, Notify, options.Unattended);
        if (_opening is { } first) Enter(first.Land.GetAwaiter().GetResult());
        _session?.Apply(options);
        if (InsideZip) Notify("The game seems to be running from inside the zip file. Extract it first, or your saves and the log will be lost.");
        else if (Log.FilePath is { } log && Path.GetDirectoryName(log) is { } at && !Same(at, AppContext.BaseDirectory)) Notify($"The log could not be written beside the game. It is in {at}.");
    }

    /// <summary>Windows runs a program opened inside a zip file from a temporary folder.</summary>
    private static bool InsideZip => OperatingSystem.IsWindows() && Path.GetFullPath(AppContext.BaseDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private void Begin(Experiment experiment, SaveEntry? source)
    {
        _menu = null;
        _ui.Reset();
        _noticeSeconds = 0; // It was about the simulation that was left.
        _session = null;
        _opening = (experiment, source, Landscape.For(experiment.Simulator.World), Stopwatch.GetTimestamp());
    }

    private void Enter(Landscape land)
    {
        var (experiment, source, _, since) = _opening!.Value;
        _opening = null;
        _session = new Session(_window, _ui, _library, experiment, source, land, Notify);
        var w = experiment.Simulator.World;
        Log.Info($"{(source is null ? "Started" : "Opened a save of")} \"{experiment.Scenario.Name}\", seed {w.Seed}, hour {w.Tick}: "
            + $"{w.Regions.Length} regions, {w.Countries.Length} countries, {w.Formations.Length} formations. Prepared in {Stopwatch.GetElapsedTime(since).TotalMilliseconds:F0} ms.");
    }

    public void Update(float seconds) => _session?.Update(seconds);

    public void Draw(Canvas canvas, Input input, float seconds)
    {
        if (input.Pressed(Key.F11)) _window.ToggleFullscreen();
        if (input.Pressed(Key.F12)) _window.SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "screenshots", $"{DateTime.Now:yyyyMMdd-HHmmss}.png"), Notify);

        if (_opening is { } next)
        {
            if (next.Land.IsCompleted) Enter(next.Land.GetAwaiter().GetResult());
            else
            {
                canvas.Clear(Look.DeepSea);
                canvas.Text(_ui.Theme.Strong, "Preparing the map", new Vector2(canvas.Size.X / 2, canvas.Size.Y / 2 - 14), 22, _ui.Theme.Ink, Align.Center);
            }
        }
        if (_session is not null)
        {
            _session.Draw(canvas, input, seconds);
            if (_session.Opened is { } other) Begin(other.Experiment, other.Source);
            else if (_session.Finished)
            {
                _session = null;
                _ui.Reset();
                _noticeSeconds = 0;
                _menu = new MainMenu(_ui, _library, Notify, _options.Unattended);
            }
        }
        else if (_menu is not null)
        {
            _menu.Draw(canvas, input, seconds);
            if (_menu.Quit) _window.Close();
            else if (_menu.Ready is { } experiment) Begin(experiment, _menu.Source);
        }
        DrawNotice(canvas, seconds);
        RunUnattended();
    }

    public string Status() => _session?.Status() ?? (_opening is { } next ? $"Preparing the map of {next.Experiment.Scenario.Name}." : "In the main menu.");

    public bool MayClose() => _options.Unattended || _session is null || _session.MayClose();

    /// <summary>After a fault, writes the running simulation to a new save. Returns what to tell the player.</summary>
    public string Rescue()
    {
        if (_options.Unattended || _session is null) return "";
        return _session.Rescue() is { } path ? $"Your simulation was saved as {Path.GetFileNameWithoutExtension(path)}." : "Your simulation could not be saved.";
    }

    private void Notify(string message)
    {
        Log.Info($"Told the player: {message}");
        _notice = message;
        _noticeSeconds = Math.Clamp(message.Length / 12f, 4, 10);
    }

    private void DrawNotice(Canvas canvas, float seconds)
    {
        if (_noticeSeconds <= 0) return;
        _noticeSeconds -= seconds;
        float room = Math.Min(460, Hud.MapArea(canvas.Size).Width - 28);
        var lines = _ui.Theme.Text.Wrap(_notice, 14, room).Take(3).Select(l => _ui.Theme.Text.Truncate(l, 14, room)).ToList();
        float width = lines.Max(l => _ui.Theme.Text.Measure(l, 14)) + 28, height = lines.Count * 19 + 14;
        // Low on the screen, clear of the panels' headings and of the in-game menu.
        float middle = _session is null ? canvas.Size.X / 2 + 200 : Hud.MapArea(canvas.Size).Center.X;
        float bottom = _session is { MenuOpen: false } ? Hud.MapArea(canvas.Size).Bottom - 6 : canvas.Size.Y - 8;
        var box = new Rect(middle - width / 2, bottom - height, width, height);
        _ui.Card(box, _ui.Theme.Raised, 9);
        for (int i = 0; i < lines.Count; i++) canvas.Text(_ui.Theme.Text, lines[i], new Vector2(box.X + 14, box.Y + 7 + i * 19), 14, _ui.Theme.Ink);
    }

    private void RunUnattended()
    {
        if (!_options.Unattended) return;
        if (_window.Frames == _options.Frames - 1 && _options.ScreenshotPath is { } path) _window.SaveScreenshot(path);
        if (_window.Frames >= _options.Frames - 1) _window.Close();
    }
}
