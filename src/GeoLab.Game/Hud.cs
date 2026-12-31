using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Engine.Platform;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>The panels around the map: clock and layers, events, timelines, and the inspector.</summary>
internal sealed partial class Hud(Ui ui, SimulationDriver driver, MapView map, Action<string> notify)
{
    private const float TopHeight = 52, LeftWidth = 316, Gap = 10, Pad = 14, StripHeight = 74, ClosedHeight = 52;
    private const float Body = 15, Small = 13;

    private readonly World w = driver.Simulator.World;
    private readonly Theme _t = ui.Theme;
    /// <summary>As on the map. Dots have a pale rim like the shields there, so even dark ones stand out.</summary>
    private readonly Color[] _countries = driver.Simulator.World.Countries.Select(c => Color.Parse(c.Def.Color)).ToArray();
    private readonly Color[] _bars = driver.Simulator.World.Countries.Select(c => Look.MarkOnPanel(Color.Parse(c.Def.Color))).ToArray();
    private readonly Color[] _names = driver.Simulator.World.Countries.Select(c => Look.TextOnPanel(Color.Parse(c.Def.Color))).ToArray();
    /// <summary>The same colours as they are on the map, for the tokens of armies.</summary>
    private readonly Color[] _mapColors = driver.Simulator.World.Countries.Select(c => Color.Parse(c.Def.Color)).ToArray();
    private readonly Dictionary<string, List<string>> _headlines = new(StringComparer.Ordinal);
    private int _minimumImportance = 2, _seen = driver.Simulator.World.Events.All.Count;
    private bool _showTimelines;
    /// <summary>Whether the events or timelines are open. In a small window they start closed, to leave room for the map.</summary>
    private bool? _leftOpen;
    private Canvas _c = null!;

    public Selection Selected { get; private set; } = Selection.None;

    private static bool Cramped(Vector2 size) => size.X < 1200;
    private static float RightWidth(Vector2 size) => Cramped(size) ? 292 : 348;

    /// <summary>The space between the panels, where the map should be framed.</summary>
    public static Rect MapArea(Vector2 size)
    {
        // In a small window the events only cover the map while they are open.
        float left = Cramped(size) ? Gap : LeftWidth + Gap * 2;
        return new(left, TopHeight + Gap * 2, size.X - left - RightWidth(size) - Gap * 2, size.Y - TopHeight - StripHeight - Gap * 4);
    }

    /// <summary>True on the frame the player asked for the in-game menu.</summary>
    public bool MenuWanted { get; private set; }

    public void Select(Selection s, bool center = false)
    {
        if (s != Selected)
        {
            ui.ResetScroll("inspector");
            _drafts.Clear();
            if (s.Kind != Selected.Kind) _editing = false;
        }
        Selected = s;
        // The relations map is about one country, so it follows the one being looked at.
        if (map.Layer == MapLayer.Relations && s.Kind == SelectionKind.Country) map.Perspective = s.Index;
        if (s.Kind == SelectionKind.Event) _event = (w.Events.All[s.Index].Tick, w.Events.All[s.Index].Headline);
        if (center && s.Kind is not (SelectionKind.None or SelectionKind.Country or SelectionKind.Headquarters or SelectionKind.Relation)) map.Camera.LookAt(map.WorldPosition(s));
    }

    public void Draw(Canvas canvas, float seconds)
    {
        _c = canvas;
        MenuWanted = false;
        FollowJumps();
        UpdateContrast(seconds);
        float height = canvas.Size.Y - TopHeight - Gap * 3;
        DrawTop(new Rect(Gap, Gap, canvas.Size.X - Gap * 2, TopHeight));
        var left = new Rect(Gap, TopHeight + Gap * 2, LeftWidth, height);
        var area = FreeArea;
        DrawStrip(new Rect(area.X, canvas.Size.Y - StripHeight - Gap, area.Width, StripHeight));
        if (!LeftOpen)
        {
            left = left with { Height = ClosedHeight }; // As wide as when it is open, so the tabs stay where they are.
            ui.Panel(left);
            DrawTabs(left);
        }
        else if (_showTimelines) DrawTimelines(Fitted(left, "timelines", 58));
        else DrawEvents(Fitted(left, "events", 90));
        float width = RightWidth(canvas.Size);
        DrawInspector(Fitted(new Rect(canvas.Size.X - width - Gap, TopHeight + Gap * 2, width, height), "inspector", 20));
    }

    /// <summary>What the panels leave free just now.</summary>
    private Rect FreeArea
    {
        get
        {
            var area = MapArea(_c.Size);
            float left = LeftOpen ? LeftWidth + Gap * 2 : area.X;
            return area with { X = left, Width = area.Right - left };
        }
    }

    private bool LeftOpen => _leftOpen ?? !Cramped(_c.Size);

    /// <summary>A panel no higher than what is in it needs.</summary>
    private Rect Fitted(Rect most, string id, float around) => most with { Height = Math.Min(most.Height, ui.ContentHeight(id) + around) };

    // ---- Clock and layers -------------------------------------------------------------------

    private void DrawTop(Rect r)
    {
        var layers = Enum.GetValues<MapLayer>().Where(l => l != MapLayer.Relations || w.HasPolitics).ToArray();
        bool small = Cramped(_c.Size);
        float padding = small ? 14 : 20, size = small ? 14 : Body;
        float Width(MapLayer layer) => _t.Strong.Measure(layer.ToString(), size) + padding;
        float choices = layers.Sum(Width) + 20;
        var right = new Rect(r.Right - choices, r.Y, choices, r.Height);
        string date = w.Now.ToDisplay();
        float clock = Math.Max(150, _t.Strong.Measure(date, 20) + 8), controls = 108 + SimulationDriver.SpeedCount * SpeedWidth + clock;
        // The clock stands over the middle of the map, or as near as the other two cards allow.
        float least = r.X + (small ? 262 : 220) + Gap;
        float middle = Math.Clamp(MapArea(_c.Size).Center.X - controls / 2, least, Math.Max(least, right.X - Gap - controls));
        var left = new Rect(r.X, r.Y, Math.Min(LeftWidth, middle - Gap - r.X), r.Height);
        DrawScenario(left);
        DrawClock(new Rect(middle, r.Y, Math.Min(controls, right.X - Gap - middle), r.Height), date);

        ui.Panel(right);
        ui.Group(right.Inset(7, 8));
        float x = right.X + 10;
        foreach (var layer in layers)
        {
            string tip = layer switch
            {
                MapLayer.Control => "Who holds each region",
                MapLayer.Terrain => "Ground that slows movement and helps defenders",
                MapLayer.Supply => "How well one country's depots reach each region",
                MapLayer.Relations => "One country's allies, and how tense it is with the others",
                _ => "What one country believes about its enemies",
            };
            if (ui.Button(new Rect(x, right.Y + 11, Width(layer), 30), layer.ToString(), map.Layer == layer, tip, size, grouped: true)) map.Layer = layer;
            x += Width(layer);
        }

        float below = r.Bottom + Gap + (LeftOpen ? 0 : ClosedHeight + Gap);
        if (map.Layer is MapLayer.Supply or MapLayer.Intelligence or MapLayer.Relations) below = DrawPerspective(below);
        DrawLegend(below);
    }

    private void DrawScenario(Rect r)
    {
        ui.Panel(r);
        if (ui.Button(new Rect(r.X + 10, r.Y + 10, 58, 32), "Menu", tooltip: "Save, open or leave (Esc)")) MenuWanted = true;
        float x = r.X + 80, room = r.Right - x - 10;
        string banner = w.Scenario.Presentation.Banner;
        _c.Text(_t.Strong, _t.Strong.Truncate(w.Scenario.Name, 17, room), new(x, r.Y + 6), 17, _t.Ink);
        _c.Text(_t.Text, _t.Text.Truncate(banner, Small, room), new(x, r.Y + 27), Small, _t.Muted);
        ui.Tooltip(new Rect(x, r.Y + 6, room, 40), $"{w.Scenario.Name}. {banner}");
    }

    private float SpeedWidth => Cramped(_c.Size) ? 25 : 31;

    private void DrawClock(Rect r, string date)
    {
        ui.Panel(r);
        float x = r.X + 10, y = r.Y + 10;
        if (ui.Button(new Rect(x, y, 68, 32), driver.Paused ? "Run" : "Pause", active: driver.Paused, tooltip: "Space")) driver.Paused = !driver.Paused;
        x += 76;
        ui.Group(new Rect(x, y - 2, SimulationDriver.SpeedCount * SpeedWidth + 4, 36));
        for (int i = 1; i <= SimulationDriver.SpeedCount; i++)
        {
            if (ui.Button(new Rect(x + 2 + (i - 1) * SpeedWidth, y, SpeedWidth, 32), i.ToString(), !driver.Paused && driver.Speed == i, $"{SimulationDriver.Describe(i)} (key {i})", grouped: true)) driver.SetSpeed(i);
        }
        x += SimulationDriver.SpeedCount * SpeedWidth + 16;
        float room = r.Right - x - 6;
        _c.Text(_t.Strong, date, new(x, r.Y + 4), 20, _t.Ink);
        string time = $"{w.Now.Hour:00}:00   Day {w.Tick / 24 + 1}", full = $"{time}   Seed {w.Seed}";
        // Part of a seed is worse than none, because it looks like a whole one.
        _c.Text(_t.Text, _t.Text.Measure(full, Small) <= room ? full : time, new(x, r.Y + 28), Small, _t.Muted);
        ui.Tooltip(new Rect(x, r.Y + 6, room, 40), $"Day {w.Tick / 24 + 1} of this simulation. Seed {w.Seed}");
    }

    /// <summary>Whose eyes the layer is seen through. Returns where the next card can go.</summary>
    private float DrawPerspective(float top)
    {
        var area = FreeArea;
        // As many rows as it takes to keep the country codes readable.
        int inRow = Math.Clamp((int)((area.Width - 104) / 38), 1, w.Countries.Length), rows = (w.Countries.Length + inRow - 1) / inRow;
        inRow = (w.Countries.Length + rows - 1) / rows;
        float chip = Math.Clamp((area.Width - 104) / inRow - 4, 34, 58);
        float width = inRow * (chip + 4) + 100;
        var r = new Rect(area.Center.X - width / 2, top, width, 12 + rows * 32);
        ui.Panel(r);
        _c.Text(_t.Text, "As seen by", new(r.X + 14, r.Y + 12), Small, _t.Muted);
        foreach (var country in w.Countries)
        {
            var b = new Rect(r.X + 90 + country.Index % inRow * (chip + 4), r.Y + 8 + country.Index / inRow * 32, chip, 28);
            bool chosen = map.Perspective == country.Index;
            if (ui.Button(b with { Height = 25 }, country.Def.Code, chosen, country.Name, Small, grouped: !chosen)) map.Perspective = country.Index;
            _c.FillRound(new Rect(b.X + 6, b.Bottom - 2, b.Width - 12, 3), 1.5f, _bars[country.Index]);
        }
        return r.Bottom + 6;
    }

    private void DrawLegend(float top)
    {
        var legend = map.Legend;
        if (legend.Length == 0) return;
        float room = FreeArea.Width - 14, wide = 0;
        // As many lines as it takes.
        var places = new List<Vector2>();
        var next = new Vector2(14, 0);
        foreach (var (label, _) in legend)
        {
            float width = _t.Text.Measure(label, Small) + 30;
            if (next.X > 14 && next.X + width > room) next = new Vector2(14, next.Y + 22);
            places.Add(next);
            next.X += width;
            wide = Math.Max(wide, next.X);
        }
        var key = new Rect(FreeArea.Center.X - wide / 2, top, wide, 30 + next.Y);
        ui.Panel(key);
        for (int i = 0; i < legend.Length; i++)
        {
            var at = new Vector2(key.X, key.Y) + places[i];
            var (label, color) = legend[i];
            if (color == Look.Self) _c.StrokeEllipse(at + new Vector2(4, 15), 4.5f, 4.5f, color, 2);
            else Dot(at + new Vector2(4, 15), color, 5);
            _c.Text(_t.Text, label, at + new Vector2(14, 7), Small, _t.Ink);
        }
    }

    /// <summary>A round mark in a country's colour.</summary>
    private void Dot(Vector2 at, Color color, float radius = 4)
    {
        _c.FillEllipse(at, radius + 1.2f, radius + 1.2f, Look.MapHalo);
        _c.FillEllipse(at, radius, radius, color);
    }

    // ---- Events -----------------------------------------------------------------------------

    private void DrawEvents(Rect r)
    {
        ui.Panel(r);
        DrawTabs(r);
        var filters = new[]
                 {
                     ("All", 1, "Every recorded event"), ("Notable", 2, "Battles, captures and encirclements"), ("Major", 3, "National decisions and lost formations"),
                 };
        float x = r.X + Pad + 8;
        _c.Text(_t.Text, "Show", new(x, r.Y + 53), Small, _t.Muted);
        x += _t.Text.Measure("Show", Small) + 8;
        foreach (var (label, level, tip) in filters)
        {
            float width = _t.Strong.Measure(label, Small) + 16;
            if (ui.Button(new Rect(x, r.Y + 50, width, 23), label, _minimumImportance == level, tip, Small, grouped: true))
            {
                _minimumImportance = level;
                ui.ResetScroll("events");
            }
            x += width + 2;
        }

        var view = new Rect(r.X + 1, r.Y + 80, r.Width - 5, r.Height - 88);
        const float line = 19;
        var events = w.Events.All;
        // Text is wrapped once per headline. Doing it every frame would grow slower as history does.
        List<string> Lines(int i) => _headlines.TryGetValue(events[i].Headline, out var known) ? known
            : _headlines[events[i].Headline] = _t.Text.Wrap(events[i].Headline, Body, view.Width - 48);
        float Height(int i) => Lines(i).Count * line + 29;
        for (; _seen < events.Count; _seen++) if (events[_seen].Importance >= _minimumImportance) ui.ShiftScroll("events", Height(_seen));
        float top = ui.BeginScroll("events", view), y = top;
        for (int i = events.Count - 1; i >= 0; i--)
        {
            var e = events[i];
            if (e.Importance < _minimumImportance) continue;
            var lines = Lines(i);
            var row = new Rect(view.X + 8, y, view.Width - 16, Height(i) - 2);
            y += Height(i);
            if (row.Bottom < view.Y || row.Y > view.Bottom) continue;

            bool chosen = Selected.Is(SelectionKind.Event, e.Id);
            ui.RowGround(row, chosen);
            if (e.Countries.Count > 0) Dot(new(row.X + 12, row.Y + 13), _countries[e.Countries[0]]);
            _c.Text(_t.Text, Stamp(e.Tick), new(row.X + 24, row.Y + 5), 12, _t.Muted);
            var font = e.Importance == 3 ? _t.Strong : _t.Text;
            for (int k = 0; k < lines.Count; k++) _c.Text(font, lines[k], new(row.X + 24, row.Y + 20 + k * line), Body, _t.Ink);
            if (ui.Clicks(row)) Select(new Selection(SelectionKind.Event, e.Id), center: true);
        }
        if (y == top) _c.Text(_t.Text, "Nothing to report yet", new(view.X + 32, y + 6), Body, _t.Muted);
        ui.EndScroll("events", Math.Max(34, y - top) + 14);
    }

    /// <summary>Names the year only once the run has crossed into another one.</summary>
    private string Stamp(long tick) => w.Scenario.Start.Year == w.Now.Year ? w.Scenario.Start.AddHours(tick).ToShortDisplay() : FullStamp(tick);

    private string FullStamp(long tick)
    {
        var date = w.Scenario.Start.AddHours(tick);
        return $"{date.ToDisplay()}, {date.Hour:00}:00";
    }

    // ---- Inspector --------------------------------------------------------------------------

    private float _x, _y, _width;

    private void DrawInspector(Rect r)
    {
        ui.Panel(r);
        var view = new Rect(r.X + 1, r.Y + 10, r.Width - 5, r.Height - 20);
        float top = ui.BeginScroll("inspector", view);
        _x = view.X + Pad - 1;
        _y = top;
        _width = view.Width - Pad * 2 + 2;
        switch (Selected.Kind)
        {
            case SelectionKind.Region: ShowRegion(w.Regions[Selected.Index]); break;
            case SelectionKind.Formation: ShowFormation(w.Formations[Selected.Index]); break;
            case SelectionKind.Country: ShowCountry(w.Countries[Selected.Index]); break;
            case SelectionKind.Headquarters: ShowHeadquarters(w.Commands[Selected.Index]); break;
            case SelectionKind.Wing: ShowWing(w.Wings[Selected.Index]); break;
            case SelectionKind.Relation: ShowRelation(Selected.Index / w.Countries.Length, Selected.Index % w.Countries.Length); break;
            case SelectionKind.Event: ShowEvent(w.Events.All[Selected.Index]); break;
            default: ShowOverview(); break;
        }
        ui.EndScroll("inspector", _y - top + 14);
    }

    private void ShowOverview()
    {
        Title("The world now", null);
        ShowWarsAndCrises();
        if (w.Wars.Count + w.Crises.Count == 0) Paragraph(w.Scenario.Description, _t.Muted);
        Space(6);
        foreach (var c in w.Countries)
        {
            bool fights = w.IsAtWar(c.Index);
            float high = fights ? 66 : 50;
            var row = new Rect(_x - 6, _y, _width + 12, high);
            ui.RowGround(row);
            Dot(new(_x + 6, _y + 16), _countries[c.Index], 5);
            _c.Text(_t.Strong, c.Name, new(_x + 20, _y + 5), 16, _t.Ink);
            _c.Text(_t.Text, StanceName(c), new(_x + _width, _y + 7), Small, _t.Muted, Align.Right);
            int regions = w.Regions.Count(r => r.Controller == c.Index), formations = w.Formations.Count(f => f.Country == c.Index && !f.Destroyed);
            _c.Text(_t.Text, $"{Count(regions, "region")}, {Count(formations, "formation")}, {c.Casualties:N0} lost", new(_x + 20, _y + 27), Small, _t.Muted);
            if (fights) ui.Meter(new Rect(_x + 20, _y + 51, _width - 20, 4), c.WarSupport / 10_000f, _bars[c.Index]);
            if (fights) ui.Tooltip(row, $"War support {Fx.Percent(c.WarSupport)}. {c.StanceReason}");
            if (ui.Clicks(row)) Select(new Selection(SelectionKind.Country, c.Index));
            _y += high + 2;
        }
        Heading("Controls");
        foreach (var (key, what) in new[]
                 {
                     ("Space, 1 to 4", "Pause, set speed"), ("Drag, wheel", "Move and zoom the map"), ("Arrows or WASD", "Move the map"),
                     ("Home", "Show the whole map"), ("Esc", "Clear selection, open the menu"), ("R", "New run with other luck"), ("F5", "Save"), ("F3", "Performance details"),
                     ("F11, F12", "Full screen, screenshot"),
                 }) Row(key, what);
    }

    private void ShowRegion(Region r)
    {
        Title(r.Name, _countries[r.Controller], r.Def.Capital ? $"Capital region, {r.Def.Terrain.ToString().ToLowerInvariant()}" : r.Def.Terrain.ToString());
        if (EditSection("region", r.Def.Id)) return;
        CountryRow("Held by", r.Controller);
        if (r.Owner != r.Controller) CountryRow("Belongs to", r.Owner);
        MeterRow("Infrastructure", r.Infrastructure, CounterArt.Condition(r.Infrastructure));
        if (r.Devastation > 0) MeterRow("Devastation", r.Devastation, CounterArt.Condition(0), "Destroyed by nuclear weapons. It does not recover.");
        if (r.Def.Fortification > 0 || r.Fortification > 0) MeterRow("Fortification", r.Fortification, _t.Muted);
        MeterRow("Supply reach", w.Countries[r.Controller].SupplyReach[r.Index], CounterArt.Condition(w.Countries[r.Controller].SupplyReach[r.Index]),
            $"How well {w.Countries[r.Controller].Name}'s depots reach this region.");
        Row("Population", r.Def.Population.ToString("N0"));
        if (r.Def.DepotCapacity > 0) Row("Depot", r.Controller == r.Owner ? $"{r.Def.DepotCapacity:N0} tons a day" : "Unusable under occupation");

        if (w.BattleIn(r.Index) is { } b) ShowBattle(b);

        var present = w.FormationsIn(r.Index).ToList();
        Heading(present.Count == 0 ? "No formations here" : "Formations");
        foreach (var f in present) FormationRow(f);
        var based = w.Wings.Where(a => a.Base == r.Index && !a.Destroyed).ToList();
        if (based.Count > 0) Heading("Air wings");
        foreach (var a in based) WingRow(a);
        History(e => e.Regions.Contains(r.Index));
    }

    private void ShowBattle(Battle b)
    {
        Heading("Battle");
        Row("Fighting for", b.Hours < 48 ? Count(b.Hours, "hour") : Count(b.Hours / 24, "day"));
        Row("Attack against defence", $"{Fx.Times(b.Ratio)} to 1");
        Row("Personnel lost, attack", b.AttackerLosses.ToString("N0"));
        Row("Personnel lost, defence", b.DefenderLosses.ToString("N0"));
        if (b.Breakthrough) Paragraph("The defence has collapsed. Attackers are moving in.", _t.Accent);
        Factors("Attack", b.AttackFactors);
        Factors("Defence", b.DefenseFactors);
    }

    private void Factors(string side, IReadOnlyList<int> factors)
    {
        var notable = factors.Select((v, i) => (Value: v, Name: Simulation.Systems.CombatModel.FactorName(w, i)))
            .Where(x => Math.Abs(x.Value - Fx.One) >= 400).OrderByDescending(x => Math.Abs(x.Value - Fx.One)).Take(4).ToList();
        if (notable.Count == 0) return;
        Space(4);
        _c.Text(_t.Text, $"{side} power changed by", new(_x, _y), Small, _t.Muted);
        _y += 19;
        foreach (var (value, name) in notable)
        {
            int change = value - Fx.One;
            Row("   " + name, (change > 0 ? "+" : "") + Fx.Percent(change), change > 0 ? CounterArt.Condition(Fx.One) : CounterArt.Condition(0));
        }
    }

    private void ShowFormation(Formation f)
    {
        Title(f.Name, _countries[f.Country], $"{f.Template.Name}, {w.Countries[f.Country].Name}");
        if (f.Destroyed)
        {
            Paragraph("This formation has been destroyed.", CounterArt.Condition(0));
            History(e => e.Formations.Contains(f.Index));
            return;
        }
        if (EditSection("formation", f.Def.Id)) return;
        RegionRow("Location", f.Location);
        if (f.Command >= 0) HeadquartersRow("Under", w.Commands[f.Command]);
        if (f.Def.Note.Length > 0) Paragraph(f.Def.Note, _t.Muted);
        Heading(f.Order.Kind switch
        {
            OrderKind.Attack => $"Attacking {w.Regions[f.Order.Target].Name}",
            OrderKind.Move => $"Moving to {w.Regions[f.Order.Target].Name}",
            OrderKind.Retreat => $"Retreating to {w.Regions[f.Order.Target].Name}",
            OrderKind.Rest => "Resting",
            _ => f.InBattle ? "Defending" : "Holding",
        });
        Paragraph(f.Order.Reason, _t.Muted);
        if (f.Order.EventId >= 0) EventLink("Why", f.Order.EventId);

        Heading("Condition");
        MeterRow("Organization", f.Organization, CounterArt.Condition(f.Organization), "Ability to fight as a unit. Low organization forces a retreat.");
        MeterRow("Morale", f.Morale, CounterArt.Condition(f.Morale));
        MeterRow("Fatigue", f.Fatigue, CounterArt.Condition(Fx.One - f.Fatigue), "Grows with fighting and marching. Lower is better.");
        MeterRow("Readiness", f.Readiness, CounterArt.Condition(f.Readiness));
        MeterRow("Maintenance", f.Maintenance, CounterArt.Condition(f.Maintenance), "Decides how fast damaged equipment is repaired. Fighting and marching wear it down.");
        MeterRow("Training", f.Training, _t.Muted);
        MeterRow("Experience", f.Experience, _t.Muted);
        if (f.Entrenchment > 0) Row("Entrenchment", "+" + Fx.Percent(f.Entrenchment) + " defence");

        Heading("Supply");
        Row("Status", f.Supply == SupplyStatus.CutOff ? "Cut off" : f.Supply.ToString(), CounterArt.SupplyColor(f.Supply));
        for (int i = 0; i < f.Supplies.Count; i++)
        {
            if (f.Uses(i)) Row(w.Scenario.Supplies[i].Name, $"{f.Supplies[i] / 1000:N0} tons, {Fx.Times(f.SupplyDays(i))} days");
        }
        Row("Last delivery", $"{Fx.Percent(f.LastDelivery)} of request");
        if (f.SupplyConstraint.Length > 0) Paragraph(f.SupplyConstraint, _t.Muted);

        Heading("Strength");
        Row("Personnel", $"{f.Personnel:N0} of {f.Template.Personnel:N0}");
        if (w.HasPolitics && f.Def.PeacetimeManning < Fx.One) Row("Kept in peace", Fx.Percent(f.Def.PeacetimeManning));
        for (int i = 0; i < f.Equipment.Count; i++)
        {
            if (f.Type.Equipment[i] == 0) continue;
            Row(w.Scenario.Equipment[i].Name, $"{f.Equipment[i]:N0} of {f.Type.Equipment[i]:N0}" + (f.Damaged[i] > 0 ? $", {f.Damaged[i]} in repair" : ""));
        }
        History(e => e.Formations.Contains(f.Index));
    }

    private void ShowCountry(Country c)
    {
        Title(c.Name, _countries[c.Index], StanceName(c));
        if (EditSection("country", c.Def.Id)) return;
        if (w.IsAtWar(c.Index) && c.StanceReason.Length > 0) Paragraph(c.StanceReason, _t.Muted);
        if (c.StanceEvent >= 0) EventLink("Decided", c.StanceEvent);
        if (c.Objective >= 0) RegionRow("Objective", c.Objective);
        if (w.HasPolitics) ShowPolitics(c);
        else ShowAirForce(c);

        Heading("Nation");
        MeterRow("War support", c.WarSupport, CounterArt.Condition(c.WarSupport));
        MeterRow("Aggression", c.Aggression, _t.Muted, "Bolder leaders attack at worse odds.");
        MeterRow("Casualty tolerance", c.CasualtyTolerance, _t.Muted);
        MeterRow("Alliance commitment", c.AllianceCommitment, _t.Muted, "How far it counts on allies, and how much it risks for them.");
        MeterRow("Intelligence", c.IntelligenceReliability, _t.Muted, "Reliability of its reports about the enemy.");
        Row("Casualties", c.Casualties.ToString("N0"));
        for (int i = 0; i < w.Countries.Length && !w.HasPolitics; i++)
        {
            if (w.Hostile(c.Index, i)) CountryRow("At war with", i);
            else if (i != c.Index && w.Friendly(c.Index, i)) CountryRow("Allied with", i);
        }

        Heading("National stocks");
        for (int i = 0; i < c.Supplies.Count; i++) Row(w.Scenario.Supplies[i].Name, $"{c.Supplies[i] / 1000:N0} tons");
        Row("Manpower", c.Manpower.ToString("N0"));
        for (int i = 0; i < c.EquipmentStock.Count; i++) Row(w.Scenario.Equipment[i].Name, c.EquipmentStock[i].ToString("N0"));

        var commands = w.Commands.Where(h => h.Country == c.Index).ToList();
        if (commands.Count > 0) Heading("Headquarters");
        foreach (var h in commands) HeadquartersRow(null, h);

        Heading("Formations");
        foreach (var f in w.Formations) if (f.Country == c.Index && !f.Destroyed) FormationRow(f);
        History(e => e.Countries.Contains(c.Index) && e.Importance >= 2);
    }

    private void ShowEvent(SimEvent e)
    {
        Title(e.Headline, e.Countries.Count > 0 ? _countries[e.Countries[0]] : null, FullStamp(e.Tick));
        if (e.Causes.Count > 0) Heading("Why it happened");
        foreach (var cause in e.Causes)
        {
            _c.Text(_t.Strong, cause.Factor, new(_x, _y), Body, _t.Ink);
            _y += 19;
            Paragraph(cause.Detail, _t.Ink);
            Space(4);
        }
        if (e.Changes.Count > 0) Heading("What changed");
        foreach (var change in e.Changes)
        {
            _c.Text(_t.Text, $"{change.Entity}, {change.Property.ToLowerInvariant()}", new(_x, _y), Small, _t.Muted);
            _y += 17;
            Paragraph($"{change.From} → {change.To}", _t.Ink);
        }

        if (e.CausedBy.Count > 0) Heading("Followed from");
        foreach (int id in e.CausedBy) EventLink(null, id);
        var later = w.Events.All.Skip(e.Id + 1).Where(o => o.CausedBy.Contains(e.Id)).Take(12).ToList();
        if (later.Count > 0) Heading("Led to");
        foreach (var o in later) EventLink(null, o.Id);

        if (e.Regions.Count + e.Formations.Count > 0) Heading("Involved");
        foreach (int r in e.Regions.Take(12)) RegionRow(null, r);
        if (e.Regions.Count > 12) Paragraph($"and {e.Regions.Count - 12} more regions", _t.Muted);
        foreach (int f in e.Formations) FormationRow(w.Formations[f]);
    }

    // ---- Building blocks --------------------------------------------------------------------

    private void Title(string text, Color? stripe, string? subtitle = null)
    {
        float indent = stripe is null ? 0 : 20;
        var lines = _t.Strong.Wrap(text, 21, _width - 34 - indent);
        float start = _y;
        if (stripe is { } color) Dot(new(_x + 6, _y + 15), color, 6);
        foreach (string line in lines)
        {
            _c.Text(_t.Strong, line, new(_x + indent, _y), 21, _t.Ink);
            _y += 26;
        }
        if (Selected.Kind != SelectionKind.None && ui.Button(new Rect(_x + _width - 26, start, 26, 26), "×", tooltip: "Back to the overview (Esc)", size: 18)) Select(Selection.None);
        _y += 2;
        if (subtitle is not null)
        {
            _c.Text(_t.Text, subtitle, new(_x + indent, _y), Body, _t.Muted);
            _y += 28;
        }
    }

    private void Heading(string text)
    {
        _y += 14;
        _c.FillRect(new Rect(_x, _y, _width, 1), _t.Edge.WithAlpha(0.7f));
        _y += 11;
        _c.Text(_t.Strong, text, new(_x, _y), 16, _t.Accent);
        _y += 25;
    }

    private void Paragraph(string text, Color color)
    {
        foreach (string line in _t.Text.Wrap(text, Body, _width))
        {
            _c.Text(_t.Text, line, new(_x, _y), Body, color);
            _y += 19;
        }
    }

    private void Space(float by) => _y += by;

    private void Row(string label, string value, Color? color = null)
    {
        _c.Text(_t.Text, label, new(_x, _y), Body, _t.Muted);
        if (_t.Text.Measure(label, Body) + _t.Text.Measure(value, Body) + 8 > _width) _y += 19;
        foreach (string line in _t.Text.Wrap(value, Body, _width))
        {
            _c.Text(_t.Text, line, new(_x + _width, _y), Body, color ?? _t.Ink, Align.Right);
            _y += 21;
        }
    }

    private void MeterRow(string label, int bps, Color color, string? tooltip = null)
    {
        _c.Text(_t.Text, label, new(_x, _y), Body, _t.Muted);
        ui.Meter(new Rect(_x + 142, _y + 7, _width - 190, 6), bps / 10_000f, color);
        _c.Text(_t.Text, Fx.Percent(bps), new(_x + _width, _y), Body, _t.Ink, Align.Right);
        if (tooltip is not null) ui.Tooltip(new Rect(_x, _y, _width, 21), tooltip);
        _y += 21;
    }

    private void CountryRow(string label, int country)
    {
        _c.Text(_t.Text, label, new(_x, _y), Body, _t.Muted);
        string name = w.Countries[country].Name;
        if (ui.Link(new(_x + _width - _t.Text.Measure(name, Body), _y), name, Body, _names[country], _width)) Select(new Selection(SelectionKind.Country, country));
        _y += 22;
    }

    private void RegionRow(string? label, int region)
    {
        string name = w.Regions[region].Name;
        if (label is not null) _c.Text(_t.Text, label, new(_x, _y), Body, _t.Muted);
        float at = label is null ? _x : _x + _width - _t.Text.Measure(name, Body);
        if (ui.Link(new(at, _y), name, Body, _t.Ink, _width)) Select(new Selection(SelectionKind.Region, region), center: true);
        _y += 22;
    }

    private void FormationRow(Formation f)
    {
        var lines = _t.Text.Wrap(f.Name, Body, _width - 40);
        float high = 26 + lines.Count * 18;
        var row = new Rect(_x - 6, _y, _width + 12, high);
        ui.RowGround(row);
        CounterArt.Draw(_c, new Rect(_x, _y + (high - 30) / 2, 30, 30), [f], _mapColors[f.Country], false, _t.Strong, true);
        for (int i = 0; i < lines.Count; i++) _c.Text(_t.Text, lines[i], new(_x + 40, _y + 3 + i * 18), Body, _t.Ink);
        _c.Text(_t.Text, f.Destroyed ? "Destroyed" : f.InBattle ? "In battle" : f.Order.Kind.ToString(), new(_x + 40, _y + high - 21), Small, _t.Muted);
        if (ui.Clicks(row)) Select(new Selection(SelectionKind.Formation, f.Index), center: true);
        _y += high + 3;
    }

    /// <summary>The whole headline, on as many lines as it takes, under its date or what it means here.</summary>
    private void EventLink(string? label, int id)
    {
        var e = w.Events.All[id];
        if (label is not null) _y += 6;
        _c.Text(_t.Text, label ?? Stamp(e.Tick), new(_x, _y), 12, _t.Muted);
        _y += 15;
        var lines = _t.Text.Wrap(e.Headline, Body, _width);
        var area = new Rect(_x, _y, _width, lines.Count * 19);
        bool hover = ui.Hovers(area);
        foreach (string line in lines)
        {
            _c.Text(_t.Text, line, new(_x, _y), Body, hover ? _t.Accent : _t.Ink);
            _y += 19;
        }
        if (ui.Clicks(area)) Select(new Selection(SelectionKind.Event, id));
        _y += 7;
    }

    private void History(Func<SimEvent, bool> about)
    {
        var events = w.Events.All;
        var recent = new List<SimEvent>();
        for (int i = events.Count - 1; i >= 0 && recent.Count < 8; i--) if (about(events[i])) recent.Add(events[i]);
        if (recent.Count == 0) return;
        Heading("Recent events");
        foreach (var e in recent) EventLink(null, e.Id);
    }

    private string StanceName(Country c) => c.Stance switch
    {
        // Leaders first meet when the clock starts.
        Stance.AtPeace => w.IsAtWar(c.Index) ? "At war" : "At peace",
        Stance.Limited => "Local attacks only",
        Stance.Offensive => "On the offensive",
        _ => "On the defensive",
    };

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";
}
