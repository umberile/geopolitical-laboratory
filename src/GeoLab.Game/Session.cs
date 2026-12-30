using System.Numerics;
using GeoLab.Engine.Core;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Engine.Platform;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>One simulation being watched: the map, the panels, the in-game menu and the player's input.</summary>
internal sealed class Session
{
    private const float MapMargin = 0.97f, AutosaveSeconds = 300;

    private readonly GameWindow _window;
    private readonly Ui _ui;
    private readonly Library _library;
    private readonly Action<string> _notify;
    private readonly Experiment _experiment;
    private readonly SimulationDriver _driver;
    private readonly MapView _map;
    private readonly Hud _hud;
    private readonly SaveBrowser _saves;
    private Vector2 _size, _pressedAt, _grabbed;
    private bool _debug, _pressedOnMap, _dragging, _menuOpen, _overwrite, _mayDiscard;
    private string _name;
    /// <summary>The save this session was opened from or last written to, which F5 may replace.</summary>
    private string? _owned;
    private readonly string? _source;
    private readonly string _autosave;
    private float _sinceAutosave;
    /// <summary>The newest revision that is safely on disk.</summary>
    private long _safe;

    public Session(GameWindow window, Ui ui, Library library, Experiment experiment, SaveEntry? source, Action<string> notify)
    {
        (_window, _ui, _library, _experiment, _notify) = (window, ui, library, experiment, notify);
        _driver = new SimulationDriver(experiment);
        _map = new MapView(World, new MapGeometry(World), ui.Theme.Text, ui.Theme.Strong);
        _hud = new Hud(ui, _driver, _map, notify);
        _saves = new SaveBrowser(ui, library);
        _source = source?.Path;
        _owned = source is { Automatic: false } ? source.Name : null;
        _name = _owned ?? experiment.Scenario.Name;
        _autosave = library.NewAutosavePath();
        _safe = experiment.Revision;
    }

    /// <summary>Set when the player opened another save from the menu.</summary>
    public (Experiment Experiment, SaveEntry Source)? Opened { get; private set; }
    /// <summary>Set when the player went back to the main menu.</summary>
    public bool Finished { get; private set; }
    public bool MenuOpen => _menuOpen;

    private World World => _experiment.Simulator.World;

    /// <summary>Prepares a particular view, for command-line starts and visual checks.</summary>
    public void Apply(StartOptions o)
    {
        for (int i = 0; i < o.Hours; i++) _experiment.Step();
        _map.Layer = o.Layer;
        if (o.Select is { } target) _hud.Select(Find(target));
        if (o.Speed > 0) _driver.SetSpeed(o.Speed);
    }

    public void Update(float seconds)
    {
        if (!_menuOpen) _driver.Update(seconds);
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
        if (!_ui.Typing) HandleKeys(input);
        // Panels report where they were last frame, which is what the player clicked on.
        if (!_ui.PointerTaken || _pressedOnMap) HandleMap(input);
        if (!_ui.Typing && !_menuOpen) MoveCamera(input, seconds);
        _map.Camera.Update(seconds);

        _map.Draw(canvas, _hud.Selected, seconds);
        _ui.Begin(canvas, input);
        _ui.Enabled = !_menuOpen;
        _hud.Draw(canvas, seconds);
        if (_hud.MenuWanted) OpenMenu();
        if (_debug) DrawDebug(canvas);
        if (_menuOpen) DrawMenu(canvas);
        _ui.End();

        _sinceAutosave += seconds;
        if (_sinceAutosave > AutosaveSeconds) Autosave();
    }

    /// <summary>Writes the autosave if there is unsaved work. Returns false if that work is still unsaved.</summary>
    private bool Autosave()
    {
        _sinceAutosave = 0;
        if (_experiment.Revision == _safe) return true;
        if (!Write(_autosave)) return false;
        _library.PruneAutosaves(_autosave, _source);
        return true;
    }

    /// <summary>
    /// Makes the work safe before leaving. If that fails, the first attempt to leave is refused and
    /// explained, and a second one goes ahead.
    /// </summary>
    public bool MayLeave()
    {
        if (Autosave() || _mayDiscard && _menuOpen) return true;
        if (!_menuOpen) OpenMenu();
        _mayDiscard = true;
        return false;
    }

    /// <summary>Tries to keep the simulation after a fault, without ever hiding that fault.</summary>
    public string? Rescue()
    {
        try
        {
            string path = _library.PathFor($"Recovered {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
            SaveFile.Write(path, _experiment);
            return path;
        }
        catch (Exception e)
        {
            Log.Error($"The simulation could not be rescued: {e}");
            return null;
        }
    }

    // ---- Input ------------------------------------------------------------------------------

    private void MoveCamera(Input input, float seconds)
    {
        var direction = new Vector2(
            (input.Held(Key.Left) || input.Held(Key.A) ? 1 : 0) - (input.Held(Key.Right) || input.Held(Key.D) ? 1 : 0),
            (input.Held(Key.Up) || input.Held(Key.W) ? 1 : 0) - (input.Held(Key.Down) || input.Held(Key.S) ? 1 : 0));
        if (direction != default) _map.Camera.Pan(direction * 700 * seconds);
    }

    private void FitMap()
    {
        _map.Camera.Bounds = _map.Bounds;
        _map.Camera.Fit(MapMargin);
    }

    private void HandleKeys(Input input)
    {
        if (input.Pressed(Key.Escape))
        {
            if (_menuOpen) _menuOpen = false;
            else if (_hud.Selected.Kind != SelectionKind.None) _hud.Select(Selection.None);
            else OpenMenu();
        }
        if (_menuOpen) return;
        if (input.Pressed(Key.Space)) _driver.Paused = !_driver.Paused;
        for (int i = 0; i < SimulationDriver.SpeedCount; i++) if (input.Pressed(Key.N1 + i)) _driver.SetSpeed(i + 1);
        if (input.Pressed(Key.Home)) FitMap();
        if (input.Pressed(Key.F3)) _debug = !_debug;
        if (input.Pressed(Key.F5)) QuickSave();
        if (input.Pressed(Key.R)) _hud.StartOver();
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

    // ---- In-game menu -----------------------------------------------------------------------

    private void OpenMenu()
    {
        _menuOpen = true;
        _overwrite = _mayDiscard = false;
        _saves.Refresh();
    }

    /// <summary>Updates this session's own save, or asks for a name if it has none.</summary>
    private void QuickSave()
    {
        if (_owned is null) OpenMenu();
        else if (Write(_library.PathFor(_owned))) _notify($"Saved as {_owned}.");
    }

    private void DrawMenu(Canvas c)
    {
        var t = _ui.Theme;
        _ui.Dim();
        _ui.Enabled = true;
        float height = Math.Min(560, c.Size.Y - 110); // Leaves room for a notice below.
        var box = new Rect(c.Size.X / 2 - 270, Math.Max(24, (c.Size.Y - height) / 2 - 20), 540, height);
        _ui.Panel(box);
        float x = box.X + 22, width = box.Width - 44;
        c.Text(t.Strong, "Save and open", new(x, box.Y + 16), 22, t.Ink);
        if (_ui.Button(new Rect(box.Right - 48, box.Y + 16, 28, 28), "×", tooltip: "Back to the simulation (Esc)", size: 18)) _menuOpen = false;

        float y = box.Y + 58;
        string before = _name;
        bool entered = _ui.TextField("save-name", new Rect(x, y, width - 118, 34), ref _name, Experiment.NameLimit, "Name for this save");
        if (_name != before) _overwrite = false;
        bool save = _ui.Button(new Rect(x + width - 110, y, 110, 34), _overwrite ? "Replace it" : "Save", active: true,
            tooltip: _overwrite ? "A save with this name already exists" : "Keeps every timeline (F5)");
        if (save || entered)
        {
            string name = Library.FileName(_name);
            if (_library.Exists(name) && !_overwrite && !name.Equals(_owned, StringComparison.OrdinalIgnoreCase)) _overwrite = true;
            else if (Write(_library.PathFor(name)))
            {
                _owned = name;
                _notify($"Saved as {name}.");
                OpenMenu();
            }
        }
        var list = new Rect(x, y + 50, width, box.Bottom - y - 50 - 64);
        if (_saves.Draw(c, list, _notify) is { } chosen) Open(chosen);

        string tip = _mayDiscard ? "The simulation could not be saved. Leaving now loses the unsaved part" : "Saves automatically first";
        if (_ui.Button(new Rect(x, box.Bottom - 50, 130, 34), _mayDiscard ? "Leave anyway" : "Main menu", tooltip: tip) && MayLeave()) Finished = true;
        if (_ui.Button(new Rect(x + 138, box.Bottom - 50, 110, 34), _mayDiscard ? "Quit anyway" : "Quit", tooltip: tip)) _window.RequestClose();
        if (_ui.Button(new Rect(x + width - 110, box.Bottom - 50, 110, 34), "Resume")) _menuOpen = false;
    }

    private bool Write(string path)
    {
        try
        {
            SaveFile.Write(path, _experiment);
            _safe = _experiment.Revision;
            _mayDiscard = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _notify($"Could not save: {e.Message}");
            return false;
        }
    }

    private void Open(SaveEntry save)
    {
        try
        {
            // Read first, because making room for another autosave could remove an old one.
            var other = SaveFile.Read(save.Path);
            if (MayLeave()) Opened = (other, save);
        }
        catch (Exception e) when (e is SaveException or IOException or UnauthorizedAccessException)
        {
            _notify($"Could not open {save.Name}: {e.Message}");
        }
    }

    // ---- Diagnostics ------------------------------------------------------------------------

    private void DrawDebug(Canvas canvas)
    {
        string text = $"{_window.FrameTimes.Average:F1} ms frame, {_window.FrameTimes.Worst:F1} worst   {canvas.Triangles:N0} triangles in {canvas.DrawCalls} calls   {_driver.StepMilliseconds:F2} ms per simulated hour   state {_driver.Simulator.StateHash():X16}";
        var area = Hud.MapArea(canvas.Size);
        canvas.FillRect(new Rect(area.X, area.Bottom - 24, area.Width, 24), Color.Black.WithAlpha(0.75f));
        canvas.Text(_ui.Theme.Text, text, new(area.X + 8, area.Bottom - 21), 13, _ui.Theme.Ink);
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
