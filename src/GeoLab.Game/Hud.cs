using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Engine.Interface;
using GeoLab.Engine.Platform;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>The command panels around the map: clock and layers, dispatches, timelines, and the inspector.</summary>
internal sealed partial class Hud(Ui ui, SimulationDriver driver, MapView map, Action<string> notify)
{
    private const float TopHeight = 52, LeftWidth = 316, RightWidth = 348, Gap = 10, Pad = 14, StripHeight = 74;
    private const float Body = 15, Small = 13;

    private readonly World w = driver.Simulator.World;
    private readonly Theme _t = ui.Theme;
    private readonly Color[] _countries = driver.Simulator.World.Countries.Select(c => Color.Parse(c.Def.Color).Mix(Color.White, 0.15f)).ToArray();
    private readonly Dictionary<string, List<string>> _headlines = new(StringComparer.Ordinal);
    private int _minimumImportance = 2, _seen = driver.Simulator.World.Events.All.Count;
    private bool _showTimelines;
    private Canvas _c = null!;

    public Selection Selected { get; private set; } = Selection.None;

    /// <summary>The space between the panels, where the map should be framed.</summary>
    public static Rect MapArea(Vector2 size) =>
        new(LeftWidth + Gap * 2, TopHeight + Gap * 2, size.X - LeftWidth - RightWidth - Gap * 4, size.Y - TopHeight - StripHeight - Gap * 4);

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
        if (_showTimelines) DrawTimelines(left);
        else DrawDispatches(left);
        DrawStrip(new Rect(LeftWidth + Gap * 2, canvas.Size.Y - StripHeight - Gap, canvas.Size.X - LeftWidth - RightWidth - Gap * 4, StripHeight));
        DrawInspector(new Rect(canvas.Size.X - RightWidth - Gap, TopHeight + Gap * 2, RightWidth, height));
    }

    // ---- Clock and layers -------------------------------------------------------------------

    private void DrawTop(Rect r)
    {
        ui.Panel(r);
        float y = r.Y + 10;
        if (ui.Button(new Rect(r.X + 10, y, 60, 32), "Menu", tooltip: "Save, open or leave (Esc)")) MenuWanted = true;
        _c.Text(_t.Strong, _t.Strong.Truncate(w.Scenario.Name, 18, r.Center.X - 210 - r.X - 94), new(r.X + 82, y - 3), 18, _t.Ink);
        string banner = w.Scenario.Presentation.Banner;
        _c.Text(_t.Text, _t.Text.Truncate(banner, 11, r.Center.X - 210 - r.X - 94 - banner.Length * 0.8f), new(r.X + 82, y + 19), 11, _t.Accent, tracking: 0.8f);

        float x = r.Center.X - 210;
        if (ui.Button(new Rect(x, y, 74, 32), driver.Paused ? "Run" : "Pause", active: driver.Paused, tooltip: "Space")) driver.Paused = !driver.Paused;
        x += 80;
        for (int i = 1; i <= SimulationDriver.SpeedCount; i++, x += 32)
        {
            if (ui.Button(new Rect(x, y, 29, 32), i.ToString(), !driver.Paused && driver.Speed == i, $"{SimulationDriver.Describe(i)} (key {i})")) driver.SetSpeed(i);
        }
        x += 14;
        _c.Text(_t.Strong, w.Now.ToDisplay().ToUpperInvariant(), new(x, y - 4), 20, _t.Ink);
        float clock = x;

        x = r.Right - Pad;
        foreach (var layer in Enum.GetValues<MapLayer>().Reverse())
        {
            if (layer == MapLayer.Relations && !w.HasPolitics) continue;
            float width = _t.Strong.Measure(layer.ToString(), Body) + (r.Width < 1200 ? 10 : 22);
            x -= width;
            string tip = layer switch
            {
                MapLayer.Control => "Who holds each region",
                MapLayer.Terrain => "Ground that slows movement and helps defenders",
                MapLayer.Supply => "How well one country's depots reach each region",
                MapLayer.Relations => "One country's allies, and how tense it is with the others",
                _ => "What one country believes about its enemies",
            };
            if (ui.Button(new Rect(x, y, width, 32), layer.ToString(), map.Layer == layer, tip)) map.Layer = layer;
            x -= 4;
        }
        string time = $"{w.Now.Hour:00}:00   Day {w.Tick / 24 + 1}", full = $"{time}   Seed {w.Seed}";
        float room = x - clock - 6;
        // Part of a seed is worse than none, because it looks like a whole one.
        _c.Text(_t.Text, _t.Text.Measure(full, Small) <= room ? full : time, new(clock, y + 18), Small, _t.Muted);
        ui.Tooltip(new Rect(clock, y - 2, room, 38), $"Day {w.Tick / 24 + 1} of this simulation. Seed {w.Seed}");

        if (map.Layer is MapLayer.Supply or MapLayer.Intelligence or MapLayer.Relations) DrawPerspective(r);
    }

    private void DrawPerspective(Rect top)
    {
        var area = MapArea(_c.Size);
        // As many rows as it takes to keep the country codes readable.
        int inRow = Math.Clamp((int)((area.Width - 90) / 36), 1, w.Countries.Length), rows = (w.Countries.Length + inRow - 1) / inRow;
        inRow = (w.Countries.Length + rows - 1) / rows;
        float chip = Math.Clamp((area.Width - 90) / inRow - 4, 32, 58);
        float width = inRow * (chip + 4) + 90;
        var r = new Rect(area.Center.X - width / 2, top.Bottom + Gap, width, 8 + rows * 30);
        ui.Panel(r);
        _c.Text(_t.Text, "As seen by", new(r.X + 12, r.Y + 10), Small, _t.Muted);
        foreach (var country in w.Countries)
        {
            var b = new Rect(r.X + 80 + country.Index % inRow * (chip + 4), r.Y + 6 + country.Index / inRow * 30, chip, 26);
            if (ui.Button(b, country.Def.Code, map.Perspective == country.Index, country.Name, Small)) map.Perspective = country.Index;
            _c.FillRect(new Rect(b.X, b.Bottom - 3, b.Width, 3), _countries[country.Index]);
        }
        if (map.Layer != MapLayer.Relations) return;
        var legend = map.RelationLegend;
        float wide = 16 + legend.Sum(l => _t.Text.Measure(l.Label, Small) + 32);
        var key = new Rect(area.Center.X - wide / 2, r.Bottom + 4, wide, 26);
        ui.Panel(key);
        float x = key.X + 12;
        foreach (var (label, color) in legend)
        {
            _c.FillRect(new Rect(x, key.Y + 7, 12, 12), color);
            _c.Text(_t.Text, label, new(x + 18, key.Y + 5), Small, _t.Ink);
            x += _t.Text.Measure(label, Small) + 32;
        }
    }

    // ---- Dispatches -------------------------------------------------------------------------

    private void DrawDispatches(Rect r)
    {
        ui.Panel(r);
        DrawTabs(r);
        float x = r.Right - Pad;
        foreach (var (label, level, tip) in new[]
                 {
                     ("All", 1, "Every recorded event"), ("Notable", 2, "Battles, captures and encirclements"), ("Major", 3, "National decisions and lost formations"),
                 }.Reverse())
        {
            float width = _t.Strong.Measure(label, Small) + 14;
            x -= width;
            if (ui.Button(new Rect(x, r.Y + 47, width, 22), label, _minimumImportance == level, tip, Small))
            {
                _minimumImportance = level;
                ui.ResetScroll("dispatches");
            }
            x -= 3;
        }

        var view = new Rect(r.X + 1, r.Y + 76, r.Width - 4, r.Height - 78);
        const float line = 18;
        var events = w.Events.All;
        // Text is wrapped once per headline. Doing it every frame would grow slower as history does.
        List<string> Lines(int i) => _headlines.TryGetValue(events[i].Headline, out var known) ? known
            : _headlines[events[i].Headline] = _t.Text.Wrap(events[i].Headline, Body, view.Width - 40);
        float Height(int i) => Lines(i).Count * line + 26;
        for (; _seen < events.Count; _seen++) if (events[_seen].Importance >= _minimumImportance) ui.ShiftScroll("dispatches", Height(_seen));
        float top = ui.BeginScroll("dispatches", view), y = top;
        for (int i = events.Count - 1; i >= 0; i--)
        {
            var e = events[i];
            if (e.Importance < _minimumImportance) continue;
            var lines = Lines(i);
            var row = new Rect(view.X, y, view.Width - 6, Height(i));
            y += row.Height;
            if (row.Bottom < view.Y || row.Y > view.Bottom) continue;

            bool chosen = Selected.Is(SelectionKind.Event, e.Id);
            if (chosen || ui.Hovers(row)) _c.FillRect(row, chosen ? _t.Raised.Mix(_t.Accent, 0.16f) : _t.Raised);
            if (e.Countries.Count > 0) _c.FillRect(new Rect(row.X + 10, row.Y + 7, 3, row.Height - 13), _countries[e.Countries[0]]);
            _c.Text(_t.Text, Stamp(e.Tick), new(row.X + 22, row.Y + 3), 12, _t.Muted);
            var font = e.Importance == 3 ? _t.Strong : _t.Text;
            for (int k = 0; k < lines.Count; k++) _c.Text(font, lines[k], new(row.X + 22, row.Y + 18 + k * line), Body, _t.Ink);
            if (ui.Clicks(row)) Select(new Selection(SelectionKind.Event, e.Id), center: true);
        }
        ui.EndScroll("dispatches", y - top + 8);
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
        var view = new Rect(r.X + 1, r.Y + 8, r.Width - 4, r.Height - 12);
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
        ui.EndScroll("inspector", _y - top + 10);
    }

    private void ShowOverview()
    {
        Title("Situation", null);
        ShowWarsAndCrises();
        if (w.Wars.Count + w.Crises.Count == 0) Paragraph(w.Scenario.Description, _t.Muted);
        Space(6);
        foreach (var c in w.Countries)
        {
            bool fights = w.IsAtWar(c.Index);
            float high = fights ? 66 : 50;
            var row = new Rect(_x - 6, _y, _width + 12, high);
            if (ui.Hovers(row)) _c.FillRect(row, _t.Raised);
            _c.FillRect(new Rect(_x, _y + 8, 3, high - 16), _countries[c.Index]);
            _c.Text(_t.Strong, c.Name, new(_x + 12, _y + 5), 17, _t.Ink);
            _c.Text(_t.Text, StanceName(c), new(_x + _width, _y + 7), Small, _t.Muted, Align.Right);
            int regions = w.Regions.Count(r => r.Controller == c.Index), formations = w.Formations.Count(f => f.Country == c.Index && !f.Destroyed);
            _c.Text(_t.Text, $"{Count(regions, "region")}, {Count(formations, "formation")}, {c.Casualties:N0} lost", new(_x + 12, _y + 27), Small, _t.Muted);
            if (fights) ui.Meter(new Rect(_x + 12, _y + 51, _width - 12, 4), c.WarSupport / 10_000f, _countries[c.Index]);
            if (fights) ui.Tooltip(row, $"War support {Fx.Percent(c.WarSupport)}. {c.StanceReason}");
            if (ui.Clicks(row)) Select(new Selection(SelectionKind.Country, c.Index));
            _y += high + 2;
        }
        Heading("Controls");
        foreach (var (key, what) in new[]
                 {
                     ("Space, 1 to 4", "Pause, set speed"), ("Drag, wheel", "Move and zoom the map"), ("Arrows or WASD", "Move the map"),
                     ("Home", "Show the whole theater"), ("Esc", "Clear selection, open the menu"), ("R", "New run with other luck"), ("F5", "Save"), ("F3", "Performance details"),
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
            _c.Text(_t.Strong, cause.Factor, new(_x, _y), Body, _t.Accent);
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
        var lines = _t.Strong.Wrap(text, 21, _width - 34);
        float start = _y;
        foreach (string line in lines)
        {
            _c.Text(_t.Strong, line, new(_x, _y), 21, _t.Ink);
            _y += 26;
        }
        if (Selected.Kind != SelectionKind.None && ui.Button(new Rect(_x + _width - 26, start, 26, 26), "×", tooltip: "Back to the overview (Esc)", size: 18)) Select(Selection.None);
        if (stripe is { } color) _c.FillRect(new Rect(_x, _y + 2, 44, 3), color);
        _y += stripe is null ? 2 : 10;
        if (subtitle is not null)
        {
            _c.Text(_t.Text, subtitle, new(_x, _y), Body, _t.Muted);
            _y += 24;
        }
    }

    private void Heading(string text)
    {
        _y += 12;
        _c.Text(_t.Strong, text, new(_x, _y), 16, _t.Ink);
        _y += 22;
        _c.FillRect(new Rect(_x, _y, _width, 1), _t.Edge);
        _y += 7;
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
        _c.Text(_t.Text, value, new(_x + _width, _y), Body, color ?? _t.Ink, Align.Right);
        _y += 21;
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
        if (ui.Link(new(_x + _width - _t.Text.Measure(name, Body), _y), name, Body, _countries[country], _width)) Select(new Selection(SelectionKind.Country, country));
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
        var row = new Rect(_x - 6, _y, _width + 12, 34);
        if (ui.Hovers(row)) _c.FillRect(row, _t.Raised);
        CounterArt.Draw(_c, new Rect(_x, _y + 4, 38, 25), f, _countries[f.Country], false, f.Destroyed);
        _c.Text(_t.Text, _t.Text.Truncate(f.Name, Body, _width - 120), new(_x + 48, _y + 8), Body, _t.Ink);
        _c.Text(_t.Text, f.Destroyed ? "Destroyed" : f.InBattle ? "In battle" : f.Order.Kind.ToString(), new(_x + _width, _y + 9), Small, _t.Muted, Align.Right);
        if (ui.Clicks(row)) Select(new Selection(SelectionKind.Formation, f.Index), center: true);
        _y += 36;
    }

    private void EventLink(string? label, int id)
    {
        var e = w.Events.All[id];
        string prefix = label is null ? Stamp(e.Tick) : label;
        _c.Text(_t.Text, prefix, new(_x, _y + 1), Small, _t.Muted);
        float indent = Math.Max(label is null ? 92 : 62, _t.Text.Measure(prefix, Small) + 12);
        if (ui.Link(new(_x + indent, _y), e.Headline, Body, _t.Ink, _width - indent)) Select(new Selection(SelectionKind.Event, id));
        _y += 23;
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
