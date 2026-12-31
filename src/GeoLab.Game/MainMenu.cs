using System.Globalization;
using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Engine.Platform;
using GeoLab.Simulation;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>
/// The first screen: start a new simulation from any scenario in the scenarios folder, or open a
/// saved one. It knows nothing about particular eras, so a new era is only a new file.
/// </summary>
/// <param name="patient">Waits for each preview, so that pictures taken unattended are always complete.</param>
internal sealed class MainMenu(Ui ui, Library library, Action<string> report, bool patient)
{
    private enum Page { Start, Open }

    private readonly List<ScenarioEntry> _scenarios = library.Scenarios();
    private readonly SaveBrowser _saves = new(ui, library);
    private Page _page;
    private int _chosen, _shown = -1;
    private string _seed = "1";
    private MapView? _map;
    /// <summary>The preview being prepared. Meanwhile the last one stays.</summary>
    private Task<MapView>? _coming;

    /// <summary>The simulation the player decided to run, once there is one.</summary>
    public Experiment? Ready { get; private set; }
    /// <summary>The save it came from, or null for a new simulation.</summary>
    public SaveEntry? Source { get; private set; }
    public bool Quit { get; private set; }

    public void Draw(Canvas c, Input input, float seconds)
    {
        const float edge = 14, side = 404, pad = 26 + edge;
        var t = ui.Theme;
        var area = new Rect(side + edge, 0, c.Size.X - side - edge, c.Size.Y);
        c.BeginScene();
        DrawPreview(c, area, seconds);
        c.EndScene();

        ui.Begin(c, input);
        var panel = new Rect(edge, edge, side - edge, c.Size.Y - edge * 2);
        ui.Panel(panel);
        c.Text(t.Text, "Geopolitical", new(pad, 34), 34, t.Ink);
        c.Text(t.Strong, "Laboratory", new(pad, 71), 34, t.Accent);

        float y = 132, half = (side - pad * 2 + edge) / 2;
        ui.Group(new Rect(pad - 3, y - 3, half * 2 + 6, 40));
        if (ui.Button(new Rect(pad, y, half, 34), "New simulation", _page == Page.Start, grouped: true)) _page = Page.Start;
        if (ui.Button(new Rect(pad + half, y, half, 34), "Open saved", _page == Page.Open, grouped: true))
        {
            _page = Page.Open;
            _saves.Refresh();
        }
        y += 54;
        var body = new Rect(pad, y, half * 2, c.Size.Y - y - 78);
        if (_page == Page.Start) DrawStart(c, body);
        else if (_saves.Draw(c, body, report) is { } save) Open(save);

        if (ui.Button(new Rect(pad, c.Size.Y - 64, 100, 32), "Quit")) Quit = true;
        ui.End();
    }

    private void DrawStart(Canvas c, Rect body)
    {
        var t = ui.Theme;
        const float footer = 104;
        var view = body with { Height = body.Height - footer };
        c.Text(t.Text, "Choose where and when to begin", new(view.X, view.Y), 14, t.Muted);
        view = new Rect(view.X, view.Y + 26, view.Width, view.Height - 26);
        float top = ui.BeginScroll("scenarios", view), y = top;
        if (_scenarios.Count == 0) c.Text(t.Text, "There are no scenarios in the scenarios folder.", new(view.X, y), 15, t.Ink);
        for (int i = 0; i < _scenarios.Count; i++)
        {
            var (path, scenario, problem) = _scenarios[i];
            var lines = t.Text.Wrap(scenario?.Description ?? problem, 14, view.Width - 34);
            if (lines.Count > 9) lines = [.. lines.Take(8), "…"];
            var row = new Rect(view.X, y, view.Width - 10, 60 + lines.Count * 18);
            y += row.Height + 6;
            bool chosen = i == _chosen;
            ui.RowGround(row, chosen, 0.45f);
            c.Text(t.Strong, t.Strong.Truncate(scenario?.Name ?? Path.GetFileName(path), 17, row.Width - 24), new(row.X + 14, row.Y + 7), 17, t.Ink);
            c.Text(t.Text, scenario is null ? "Cannot be started" : $"{scenario.Start.ToDisplay()}   {scenario.Presentation.Banner}", new(row.X + 14, row.Y + 29), 13, scenario is null ? CounterArt.Condition(0) : t.Accent);
            for (int k = 0; k < lines.Count; k++) c.Text(t.Text, lines[k], new(row.X + 14, row.Y + 50 + k * 18), 14, chosen ? t.Ink : t.Muted);
            if (ui.Clicks(row)) _chosen = i;
        }
        ui.EndScroll("scenarios", y - top);

        float at = body.Bottom - footer + 14;
        c.Text(t.Text, "Seed", new(body.X, at + 6), 15, t.Muted);
        ui.TextField("seed", new Rect(body.X + 50, at, body.Width - 164, 32), ref _seed, 19, "1");
        ui.Tooltip(new Rect(body.X, at, 230, 32), "Sets the run of luck. The same scenario, seed and changes always give the same history.");
        if (ui.Button(new Rect(body.Right - 106, at, 106, 32), "Random")) _seed = Random.Shared.NextInt64(1, 1_000_000_000).ToString(CultureInfo.InvariantCulture);

        var selected = _chosen < _scenarios.Count ? _scenarios[_chosen].Scenario : null;
        bool valid = ulong.TryParse(_seed.Trim() is { Length: > 0 } typed ? typed : "1", NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed);
        if (!valid) c.Text(t.Text, "The seed must be a whole number.", new(body.X, at + 48), 15, CounterArt.Condition(0));
        else if (selected is not null && ui.Button(new Rect(body.X, at + 44, body.Width, 40), "Begin", active: true, size: 17)) Ready = new Experiment(selected, seed);
    }

    private void Open(SaveEntry save)
    {
        try
        {
            Ready = SaveFile.Read(save.Path);
            Source = save;
        }
        catch (Exception e) when (e is SaveException or IOException or UnauthorizedAccessException)
        {
            report($"Could not open {save.Name}: {e.Message}");
        }
    }

    /// <summary>The chosen scenario's opening map, beside the menu.</summary>
    private void DrawPreview(Canvas c, Rect area, float seconds)
    {
        if (_shown != _chosen)
        {
            _shown = _chosen;
            _coming = _chosen < _scenarios.Count && _scenarios[_chosen].Scenario is { } s ? Task.Run(() => Preview(s)) : null;
            if (_coming is null) _map = null;
        }
        if (_coming is { } coming && (patient || coming.IsCompleted)) (_map, _coming) = (coming.GetAwaiter().GetResult(), null);
        // A save may be from any scenario, so the opening map would be misleading beside the list.
        if (_map is null || _page == Page.Open)
        {
            c.Clear(Look.DeepSea);
            return;
        }
        if (_map.Camera.Viewport != area)
        {
            _map.Camera.Viewport = area;
            _map.Camera.Bounds = _map.Bounds;
            _map.Camera.Fit(0.9f);
        }
        _map.Draw(c, Selection.None, seconds);
    }

    private async Task<MapView> Preview(ScenarioFile s)
    {
        var world = new Simulator(s, 1).World;
        return new MapView(world, await Landscape.For(world), ui.Theme.Text, ui.Theme.Strong);
    }
}
