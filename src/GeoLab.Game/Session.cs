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
    private readonly Action<string> _notify;
    private readonly Experiment _experiment;
    private readonly SimulationDriver _driver;
    private readonly MapView _map;
    private readonly Hud _hud;
    private readonly SaveBrowser _saves;
    private Vector2 _size, _pressedAt, _grabbed;
    private bool _debug, _pressedOnMap, _dragging, _menuOpen;
    private string _name;
    private readonly SaveKeeper _keeper;
    private float _sinceAutosave;
    /// <summary>
    /// The way of leaving that was refused because the work could not be saved. Only repeating that
    /// same way goes ahead, so agreeing to quit is not agreeing to open something else.
    /// </summary>
    private readonly Consent _leaving = new(), _replacing = new();
    private const string ToMenu = "menu", ToQuit = "quit";

    public Session(GameWindow window, Ui ui, Library library, Experiment experiment, SaveEntry? source, Landscape land, Action<string> notify)
    {
        (_window, _ui, _experiment, _notify) = (window, ui, experiment, notify);
        _driver = new SimulationDriver(experiment);
        _map = new MapView(World, land, ui.Theme.Text, ui.Theme.Strong);
        _hud = new Hud(ui, _driver, _map, notify);
        _saves = new SaveBrowser(ui, library);
        _keeper = new SaveKeeper(library, experiment, source);
        _name = _keeper.OwnedName ?? experiment.Scenario.Name;
    }

    /// <summary>Set when the player opened another save from the menu.</summary>
    public (Experiment Experiment, SaveEntry Source)? Opened { get; private set; }
    /// <summary>Set when the player went back to the main menu.</summary>
    public bool Finished { get; private set; }
    public bool MenuOpen => _menuOpen;

    private World World => _experiment.Simulator.World;

    private int _startZoom = 1;
    private bool _hints = true;

    /// <summary>
    /// For the log. The state and the number of changes let a developer repeat the run elsewhere and check
    /// that this computer reached exactly the same result.
    /// </summary>
    public string Status() => $"{_experiment.Scenario.Name}, seed {World.Seed}, hour {World.Tick}, state {_driver.Simulator.StateHash():X16}, "
        + $"{_driver.Simulator.InterventionLog.Count} changes by the player, {_experiment.Timelines.Count} timelines. {_driver.TakeTimings()}. Map: {_map.Layer}, zoom {_map.Camera.Zoom:F3}.";

    /// <summary>Prepares a particular view, for command-line starts and visual checks.</summary>
    public void Apply(StartOptions o)
    {
        for (int i = 0; i < o.Hours; i++) _experiment.Step();
        if (o.Hours > 0) _map.CatchUp();
        _map.Layer = o.Layer;
        if (o.Select is { } target) _hud.Select(Find(target));
        if (o.Speed > 0) _driver.SetSpeed(o.Speed);
        _startZoom = o.Zoom;
        _hints = !o.Unattended; // A picture must not depend on where the pointer happens to be.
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
            if (first)
            {
                FitMap();
                if (_startZoom > 1) _map.Camera.LookAt(_map.WorldPosition(_hud.Selected));
                _map.Camera.ZoomAt(_map.Camera.Viewport.Center, _startZoom);
            }
            else _map.Camera.Resize(MapMargin);
        }
        if (!_ui.Typing) HandleKeys(input);
        // Panels report where they were last frame, which is what the player clicked on.
        if (!_menuOpen && (!_ui.PointerTaken || _pressedOnMap)) HandleMap(input);
        if (!_ui.Typing && !_menuOpen) MoveCamera(input, seconds);
        _map.Camera.Update(seconds);

        canvas.BeginScene();
        _map.Draw(canvas, _hud.Selected, seconds);
        canvas.EndScene();
        bool onMap = !_ui.PointerTaken; // Asked before the panels of the last frame are forgotten.
        _ui.Begin(canvas, input);
        _ui.Enabled = !_menuOpen;
        if (_hints && onMap && !_dragging && !_menuOpen && _map.Describe(input.Mouse) is { } crowd) _ui.Hint(crowd);
        _hud.Draw(canvas, seconds);
        if (_hud.MenuWanted) OpenMenu();
        if (_debug) DrawDebug(canvas);
        if (_menuOpen) DrawMenu(canvas);
        _ui.End();

        _sinceAutosave += seconds;
        if (_sinceAutosave > AutosaveSeconds) Attempt(() => _keeper.Autosave(), "Could not save automatically");
    }

    /// <summary>Called when the window is about to close.</summary>
    public bool MayClose() => MayLeave(ToQuit);

    /// <summary>
    /// Makes the work safe before leaving. If that fails, the first attempt is refused and explained,
    /// and repeating it goes ahead.
    /// </summary>
    private bool MayLeave(string way, string? opening = null)
    {
        bool asked = _menuOpen && _leaving.Asked == way, agreed = asked && _leaving.Give(way);
        if (asked && !agreed) return false;
        if (Attempt(() => _keeper.Autosave(opening), "Continuing loses the unsaved part of this simulation. Could not save")) return true;
        if (agreed) return true;
        if (!_menuOpen) OpenMenu();
        _leaving.Give(way);
        return false;
    }

    /// <summary>Tries to keep the simulation after a fault, without ever hiding that fault.</summary>
    public string? Rescue()
    {
        try
        {
            return _keeper.Rescue();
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
        if (_pressedOnMap && input.Released(MouseButton.Left) && !_dragging) _hud.Select(_map.Pick(input.Mouse, _hud.Selected));
        if (!input.Down(MouseButton.Left)) _pressedOnMap = _dragging = false;
    }

    // ---- In-game menu -----------------------------------------------------------------------

    private void OpenMenu()
    {
        _menuOpen = true;
        _replacing.Clear();
        _leaving.Clear();
        _pressedOnMap = _dragging = false; // The map must not follow the pointer behind the menu.
        _saves.Refresh();
    }

    /// <summary>Updates this session's own save, or asks for a name if it has none.</summary>
    private void QuickSave()
    {
        if (_keeper.Owned is null) OpenMenu();
        else Attempt(() => _notify($"Saved as {_keeper.SaveOwned()}."));
    }

    private void DrawMenu(Canvas c)
    {
        var t = _ui.Theme;
        _ui.Dim();
        _ui.Enabled = true;
        float height = Math.Min(560, c.Size.Y - 130); // Leaves room for a notice below.
        var box = new Rect(c.Size.X / 2 - 270, Math.Max(24, (c.Size.Y - height) / 2 - 20), 540, height);
        _ui.Panel(box);
        float x = box.X + 22, width = box.Width - 44;
        c.Text(t.Strong, "Save and open", new(x, box.Y + 16), 22, t.Ink);
        if (_ui.Button(new Rect(box.Right - 48, box.Y + 16, 28, 28), "×", tooltip: "Back to the simulation (Esc)", size: 18)) _menuOpen = false;

        float y = box.Y + 58;
        bool entered = _ui.TextField("save-name", new Rect(x, y, width - 118, 34), ref _name, Experiment.NameLimit, "Name for this save");
        // The question lapses when the name changes or the other save is deleted.
        if (_replacing.Asked is { } asked && (asked != _name || !_keeper.WouldReplace(_name))) _replacing.Clear();
        bool replace = _replacing.Asked is not null;
        bool save = _ui.Button(new Rect(x + width - 110, y, 110, 34), replace ? "Replace it" : "Save", active: true,
            tooltip: replace ? "A save with this name already exists" : "Keeps every timeline (F5)");
        if ((save || entered) && (!_keeper.WouldReplace(_name) || _replacing.Give(_name))
            && Attempt(() => _notify($"Saved as {_name = _keeper.Save(_name)}."))) OpenMenu();
        var list = new Rect(x, y + 50, width, box.Bottom - y - 50 - 64);
        if (_saves.Draw(c, list, _notify, _leaving.Asked) is { } chosen) Open(chosen);

        bool menu = _leaving.Asked == ToMenu, quit = _leaving.Asked == ToQuit;
        if (_ui.Button(new Rect(x, box.Bottom - 50, 130, 34), menu ? "Leave anyway" : "Main menu", tooltip: menu ? SaveBrowser.Loses : "Saves automatically first") && MayLeave(ToMenu)) Finished = true;
        if (_ui.Button(new Rect(x + 138, box.Bottom - 50, 110, 34), quit ? "Quit anyway" : "Quit", tooltip: quit ? SaveBrowser.Loses : "Saves automatically first")) _window.RequestClose();
        if (_ui.Button(new Rect(x + width - 110, box.Bottom - 50, 110, 34), "Resume")) _menuOpen = false;
    }

    /// <summary>Runs something that writes to disk. Returns false, and says why, if it could not.</summary>
    private bool Attempt(Action write, string failure = "Could not save")
    {
        try
        {
            write();
            _sinceAutosave = 0;
            _leaving.Clear();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _sinceAutosave = 0;
            _notify($"{failure}: {e.Message}");
            return false;
        }
    }

    private void Open(SaveEntry save)
    {
        try
        {
            var other = SaveFile.Read(save.Path); // A save that cannot be read is no reason to leave.
            if (MayLeave(save.Path, save.Path)) Opened = (other, save);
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
        var lines = _ui.Theme.Text.Wrap(text, 13, area.Width - 16);
        float top = area.Bottom - lines.Count * 18 - 6;
        canvas.FillRound(new Rect(area.X, top, area.Width, area.Bottom - top), 9, _ui.Theme.Panel);
        for (int i = 0; i < lines.Count; i++) canvas.Text(_ui.Theme.Text, lines[i], new(area.X + 8, top + 3 + i * 18), 13, _ui.Theme.Ink);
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
            "headquarters" => new Selection(SelectionKind.Headquarters, World.Commands.FirstOrDefault(h => h.Def.Id == id)?.Index ?? -1),
            "wing" => new Selection(SelectionKind.Wing, World.Wings.FirstOrDefault(a => a.Def.Id == id)?.Index ?? -1),
            "relation" when id.Split('/') is [var a, var b] && World.Countries.FirstOrDefault(c => c.Def.Id == a) is { } x && World.Countries.FirstOrDefault(c => c.Def.Id == b) is { } y => new Selection(SelectionKind.Relation, x.Index * World.Countries.Length + y.Index),
            "event" => new Selection(SelectionKind.Event, int.TryParse(id, out int n) && n < World.Events.All.Count ? n : -1),
            _ => Selection.None,
        };
        return found.Index >= 0 ? found : throw new ArgumentException($"Nothing in this scenario matches '{text}'.");
    }
}
