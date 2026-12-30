using System.Numerics;
using GeoLab.Engine.Core;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Engine.Platform;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Game;

/// <summary>Connects the simulation, the map, the panels and the player's input.</summary>
internal sealed class GameApp : IGame
{
    private readonly GameWindow _window;
    private readonly StartOptions _options;
    private readonly Ui _ui;
    private readonly SimulationDriver _driver;
    private MapView _map = null!;
    private Hud _hud = null!;
    private Vector2 _size;
    private bool _debug;
    private bool _pressedOnMap;
    private Vector2 _pressedAt, _grabbed;
    private bool _dragging;
    private string _notice = "";
    private float _noticeSeconds;

    public GameApp(GameWindow window, ScenarioFile scenario, StartOptions options, string assets)
    {
        _window = window;
        _options = options;
        string fonts = Path.Combine(assets, "fonts");
        _ui = new Ui(new Theme
        {
            Text = new Font(Path.Combine(fonts, "IBMPlexSansCondensed-Regular.ttf")),
            Strong = new Font(Path.Combine(fonts, "IBMPlexSansCondensed-SemiBold.ttf")),
            Ink = Color.Parse(scenario.Presentation.Ink),
            Accent = Color.Parse(scenario.Presentation.Accent),
        });
        _driver = new SimulationDriver(scenario, options.Seed, options.Hours);
        BuildViews();
        _map.Layer = options.Layer;
        if (options.Select is { } target) _hud.Select(Find(target));
        if (options.Speed > 0) _driver.SetSpeed(options.Speed);
    }

    private const float MapMargin = 0.97f;

    private World World => _driver.Simulator.World;

    /// <summary>The views belong to one world, so a restart replaces them.</summary>
    private void BuildViews()
    {
        var old = _map;
        _map = new MapView(World, new MapGeometry(World), _ui.Theme.Text, _ui.Theme.Strong)
        {
            Layer = old?.Layer ?? MapLayer.Control,
            Perspective = old?.Perspective ?? 0,
        };
        _hud = new Hud(_ui, _driver, _map, World);
        _size = default;
    }

    public void Update(float seconds) => _driver.Update(seconds);

    private void MoveCamera(Input input, float seconds)
    {
        var direction = new Vector2(
            (input.Held(Key.Left) || input.Held(Key.A) ? 1 : 0) - (input.Held(Key.Right) || input.Held(Key.D) ? 1 : 0),
            (input.Held(Key.Up) || input.Held(Key.W) ? 1 : 0) - (input.Held(Key.Down) || input.Held(Key.S) ? 1 : 0));
        if (direction != default) _map.Camera.Pan(direction * 700 * seconds);
        _map.Camera.Update(seconds);
    }

    public void Draw(Canvas canvas, Input input, float seconds)
    {
        if (canvas.Size != _size)
        {
            bool first = _size == default;
            _size = canvas.Size;
            _map.Camera.Viewport = Hud.MapArea(_size);
            if (first) FitMap();
            else _map.Camera.Resize(MapMargin);
        }
        HandleKeys(input);
        // Panels report where they were last frame, which is what the player clicked on.
        if (!_ui.PointerTaken || _pressedOnMap) HandleMap(input);
        MoveCamera(input, seconds);

        _map.Draw(canvas, _hud.Selected, seconds);
        _ui.Begin(canvas, input);
        _hud.Draw(canvas);
        _ui.End();
        if (_debug) DrawDebug(canvas);
        DrawNotice(canvas, seconds);
        RunUnattended();
    }

    private void FitMap()
    {
        _map.Camera.Bounds = _map.Bounds;
        _map.Camera.Fit(MapMargin);
    }

    private void HandleKeys(Input input)
    {
        if (input.Pressed(Key.Space)) _driver.Paused = !_driver.Paused;
        for (int i = 0; i < SimulationDriver.SpeedCount; i++) if (input.Pressed(Key.N1 + i)) _driver.SetSpeed(i + 1);
        if (input.Pressed(Key.Escape)) _hud.Select(Selection.None);
        if (input.Pressed(Key.Home)) FitMap();
        if (input.Pressed(Key.F3)) _debug = !_debug;
        if (input.Pressed(Key.F11)) _window.ToggleFullscreen();
        if (input.Pressed(Key.F12)) _window.SaveScreenshot(Path.Combine(AppContext.BaseDirectory, "screenshots", $"{DateTime.Now:yyyyMMdd-HHmmss}.png"), Notify);
        if (input.Pressed(Key.R))
        {
            _driver.Restart(_driver.Seed + 1);
            BuildViews();
            _map.Camera.Viewport = Hud.MapArea(_window.Canvas.Size);
            _size = _window.Canvas.Size;
            FitMap();
        }
    }

    private void HandleMap(Input input)
    {
        if (input.Wheel != 0) _map.Camera.ZoomAt(input.Mouse, MathF.Pow(1.18f, input.Wheel));
        if (input.Clicked(MouseButton.Left))
        {
            _pressedOnMap = true;
            _dragging = false;
            _pressedAt = input.Mouse;
            _grabbed = _map.Camera.ToWorld(input.Mouse);
        }
        // A press that barely moves is a click, not a drag.
        if (_pressedOnMap && Vector2.Distance(_pressedAt, input.Mouse) >= 5) _dragging = true;
        if (_pressedOnMap && _dragging) _map.Camera.Hold(_grabbed, input.Mouse);
        if (_pressedOnMap && input.Released(MouseButton.Left) && !_dragging) _hud.Select(_map.Pick(input.Mouse));
        if (!input.Down(MouseButton.Left)) _pressedOnMap = false;
    }

    private void Notify(string message)
    {
        _notice = message;
        _noticeSeconds = 4;
    }

    private void DrawNotice(Canvas canvas, float seconds)
    {
        if (_noticeSeconds <= 0) return;
        _noticeSeconds -= seconds;
        var area = Hud.MapArea(canvas.Size);
        string text = _ui.Theme.Text.Truncate(_notice, 13, area.Width - 24);
        float width = _ui.Theme.Text.Measure(text, 13) + 24;
        var box = new Rect(area.Center.X - width / 2, area.Bottom - 64, width, 28);
        canvas.FillRect(box, _ui.Theme.Panel);
        canvas.Text(_ui.Theme.Text, text, new(box.X + 12, box.Y + 5), 13, _ui.Theme.Ink);
    }

    private void DrawDebug(Canvas canvas)
    {
        string text = $"{_window.FrameTimes.Average:F1} ms frame, {_window.FrameTimes.Worst:F1} worst   {canvas.Triangles:N0} triangles in {canvas.DrawCalls} calls   {_driver.StepMilliseconds:F2} ms per simulated hour   state {_driver.Simulator.StateHash():X16}";
        var area = Hud.MapArea(canvas.Size);
        canvas.FillRect(new Rect(area.X, area.Bottom - 24, area.Width, 24), Color.Black.WithAlpha(0.75f));
        canvas.Text(_ui.Theme.Text, text, new(area.X + 8, area.Bottom - 21), 13, _ui.Theme.Ink);
    }

    private void RunUnattended()
    {
        if (!_options.Unattended) return;
        if (_window.Frames == _options.Frames - 1 && _options.ScreenshotPath is { } path) _window.SaveScreenshot(path);
        if (_window.Frames >= _options.Frames - 1) _window.Close();
    }

    /// <summary>Reads a selection such as "region:ravn", "country:varn" or "event:12".</summary>
    private Selection Find(string text)
    {
        string[] parts = text.Split(':', 2);
        string id = parts.Length == 2 ? parts[1] : "";
        var found = parts[0] switch
        {
            "region" => new Selection(SelectionKind.Region, World.Regions.FirstOrDefault(r => r.Def.Id == id)?.Index ?? -1),
            "formation" => new Selection(SelectionKind.Formation, World.Formations.FirstOrDefault(f => f.Def.Id == id)?.Index ?? -1),
            "country" => new Selection(SelectionKind.Country, World.Countries.FirstOrDefault(c => c.Def.Id == id)?.Index ?? -1),
            "event" => new Selection(SelectionKind.Event, int.TryParse(id, out int n) && n < World.Events.All.Count ? n : -1),
            _ => Selection.None,
        };
        return found.Index >= 0 ? found : throw new ArgumentException($"Nothing in this scenario matches '{text}'.");
    }
}
