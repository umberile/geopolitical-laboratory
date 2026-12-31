using System.Diagnostics;
using GeoLab.Engine.Core;
using System.Globalization;
using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

/// <summary>The parts of the panels that travel in time, compare timelines and change the world.</summary>
internal sealed partial class Hud
{
    private readonly Dictionary<string, string> _drafts = new(StringComparer.Ordinal);
    private int _jumps = driver.Experiment.Jumps, _timeline = driver.Experiment.Current.Id;
    private (long Tick, string Headline) _event;
    private bool _editing;
    private Timeline? _other;
    private readonly Consent _deleting = new();
    private (long Tick, long Revision) _comparedAt = Never;
    private static readonly (long, long) Never = (-1, -1);
    private float _sinceCompared;

    private Experiment Lab => driver.Experiment;

    /// <summary>Runs the scenario again from the start with the next seed, keeping what came before.</summary>
    public void StartOver()
    {
        driver.Paused = true;
        ulong seed = w.Seed + 1;
        while (Lab.Timelines.Any(t => t.Seed == seed)) seed++;
        var t = Lab.StartOver(seed);
        FollowJumps();
        notify($"Started timeline '{t.Name}' from the beginning. Earlier timelines are kept.");
    }

    /// <summary>
    /// Forgets whatever belonged to the hour that was left. Must run straight after every jump,
    /// because the selected event may no longer exist.
    /// </summary>
    private void FollowJumps()
    {
        var events = w.Events.All;
        if (_jumps == Lab.Jumps && _timeline == Lab.Current.Id) return;
        if (_jumps != Lab.Jumps)
        {
            map.Snap();
            if (Selected.Kind == SelectionKind.Event && (Selected.Index >= events.Count || (events[Selected.Index].Tick, events[Selected.Index].Headline) != _event)) Select(Selection.None);
            _seen = events.Count;
            ui.ResetScroll("events");
        }
        if (_timeline != Lab.Current.Id && _other == Lab.Current) _other = null;
        (_jumps, _timeline, _comparedAt, _judgedAt) = (Lab.Jumps, Lab.Current.Id, Never, Never);
        _drafts.Clear();
    }

    private void DrawTabs(Rect r)
    {
        float half = (r.Width - Pad * 2 - 4) / 2;
        ui.Group(new Rect(r.X + Pad - 3, r.Y + 9, r.Width - Pad * 2 + 6, 34));
        if (ui.Button(new Rect(r.X + Pad, r.Y + 12, half, 28), "Events", LeftOpen && !_showTimelines, Hint("What has happened", timelines: false), grouped: true)) Open(timelines: false);
        string label = Lab.Timelines.Count == 1 ? "Timelines" : $"Timelines ({Lab.Timelines.Count})";
        if (ui.Button(new Rect(r.X + Pad + half + 4, r.Y + 12, half, 28), label, LeftOpen && _showTimelines, Hint("Other runs of the same simulation", timelines: true), grouped: true)) Open(timelines: true);
    }

    private string Hint(string what, bool timelines) => LeftOpen && _showTimelines == timelines ? what + ". Click again to close" : what;

    /// <summary>Opens one of the two lists, or closes the one that is open.</summary>
    private void Open(bool timelines)
    {
        _leftOpen = !LeftOpen || _showTimelines != timelines;
        _showTimelines = timelines;
    }

    // ---- Time strip -------------------------------------------------------------------------

    /// <summary>The recorded history of this timeline. Drag along it to revisit any hour.</summary>
    private void DrawStrip(Rect r)
    {
        ui.Panel(r);
        var line = Lab.Current;
        float x = r.Right - Pad;
        if (ui.Button(new Rect(x - 92, r.Y + 8, 92, 24), "Branch here", tooltip: "Start a new timeline from this hour and leave this one as it is", size: Small))
        {
            var branch = Lab.Branch();
            (_showTimelines, _leftOpen) = (true, true);
            notify($"Started '{branch.Name}'. '{line.Name}' is kept as it was.");
            return;
        }
        if (Lab.Rewound && ui.Button(new Rect(x - 170, r.Y + 8, 74, 24), "Latest", tooltip: "Go to the last simulated hour", size: Small)) GoTo(line.End);
        float room = r.Width - Pad * 2 - 180;
        long day = w.Tick / 24 + 1, days = line.End / 24 + 1;
        string state = Lab.Rewound ? $"Watching the past: day {day} of {days}" : $"At the latest hour, day {day}";
        string name = _t.Strong.Truncate(line.Name, Body, room * 0.45f);
        float after = _t.Strong.Measure(name, Body) + 12;
        // The day matters more than the wording, and the wording more than the timeline's name.
        if (after + _t.Text.Measure(state, Small) > room) state = Lab.Rewound ? $"Day {day} of {days}" : $"Day {day}, latest";
        if (after + _t.Text.Measure(state, Small) > room) (name, after) = ("", 0);
        _c.Text(_t.Strong, name, new(r.X + Pad, r.Y + 10), Body, _t.Ink);
        _c.Text(_t.Text, _t.Text.Truncate(state, Small, room - after), new(r.X + Pad + after, r.Y + 12), Small, Lab.Rewound ? _t.Accent : _t.Muted);

        ui.Tooltip(new Rect(r.X + Pad, r.Y + 6, room, 28), "Drag the marker below to revisit any hour. Marks above the line are captures, crises, wars and changes. Marks below it are branches.");

        var track = new Rect(r.X + Pad, r.Y + 48, r.Width - Pad * 2, 6);
        long end = Math.Max(1, line.End);
        float At(long tick) => track.X + track.Width * tick / end;
        ui.Meter(track, (float)w.Tick / end, _t.Accent.Mix(_t.Edge, 0.35f));
        float last = -10;
        foreach (var e in line.Events)
        {
            // Captures and national decisions are landmarks. More than one per few pixels is noise.
            if (e.Kind is not (EventKind.RegionCaptured or EventKind.RegionLiberated or EventKind.Intervention or EventKind.WarBegan or EventKind.PeaceMade or EventKind.CrisisBegan or EventKind.NuclearStrike)) continue;
            float mark = At(e.Tick);
            bool change = e.Kind is EventKind.Intervention or EventKind.WarBegan or EventKind.PeaceMade or EventKind.CrisisBegan;
            if (!change && mark - last < 3) continue;
            last = mark;
            var color = e.Kind == EventKind.NuclearStrike ? CounterArt.Condition(0) : change || e.Countries.Count == 0 ? Look.Fair : _bars[e.Countries[0]];
            _c.FillEllipse(new(mark, track.Y - (change ? 9 : 6)), change ? 3.4f : 2.2f, change ? 3.4f : 2.2f, color.WithAlpha(e.Tick > w.Tick ? 0.45f : 1));
        }
        foreach (var t in Lab.Timelines)
        {
            if (t.Parent == line.Id && t.BranchTick <= line.End) _c.FillRound(new Rect(At(t.BranchTick) - 1, track.Bottom + 2, 2, 7), 1, _t.Ink);
        }
        var grip = track.Inset(-6, -10);
        ui.Knob(new(At(w.Tick), track.Center.Y), ui.Hovers(grip));

        if (line.End > 0 && ui.Drag("strip", grip, track, out float share))
        {
            driver.Paused = true;
            GoTo((long)Math.Round((double)share * line.End));
        }
    }

    private void GoTo(long tick)
    {
        if (tick == Lab.Tick) return; // Asked in every frame while the marker is held.
        long from = Lab.Tick, start = Stopwatch.GetTimestamp();
        Lab.GoTo(tick);
        Log.Info($"Went from hour {from} to {Lab.Tick} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} ms.");
        FollowJumps();
    }

    // ---- Timelines --------------------------------------------------------------------------

    private void DrawTimelines(Rect r)
    {
        ui.Panel(r);
        DrawTabs(r);
        var view = new Rect(r.X + 1, r.Y + 50, r.Width - 5, r.Height - 58);
        float top = ui.BeginScroll("timelines", view);
        _x = view.X + Pad - 1;
        _y = top + 4;
        _width = view.Width - Pad * 2 + 2;
        Timeline? open = null, delete = null;
        foreach (var t in Lab.Timelines)
        {
            bool current = t == Lab.Current;
            var row = new Rect(_x - 4, _y, _width + 8, 84);
            ui.RowGround(row, current, 0.55f);
            if (current)
            {
                string name = _drafts.GetValueOrDefault("timeline", t.Name);
                bool typing = ui.TextField("timeline", new Rect(row.X + 10, row.Y + 6, row.Width - 18, 26), ref name, Experiment.NameLimit);
                _drafts["timeline"] = name;
                if (typing || !ui.Typing && name != t.Name)
                {
                    Lab.Rename(t, name);
                    _drafts.Remove("timeline");
                }
            }
            else _c.Text(_t.Strong, _t.Strong.Truncate(t.Name, 16, row.Width - 22), new(row.X + 12, row.Y + 8), 16, _t.Ink);

            var parent = Lab.Timelines.FirstOrDefault(p => p.Id == t.Parent);
            string origin = t.Parent < 0 ? $"From the start, seed {t.Seed}" : $"From day {t.BranchTick / 24 + 1} of {(parent is null ? "a deleted timeline" : $"'{parent.Name}'")}";
            _c.Text(_t.Text, _t.Text.Truncate($"{Count((int)(t.End / 24 + 1), "day")}, {Count(t.Interventions.Count, "change")}. {origin}", Small, row.Width - 22), new(row.X + 12, row.Y + 34), Small, _t.Muted);
            if (!current)
            {
                if (ui.Button(new Rect(row.X + 10, row.Y + 54, 60, 24), "Open", tooltip: "Watch this timeline at the same hour", size: Small)) open = t;
                bool compared = _other == t;
                if (ui.Button(new Rect(row.X + 74, row.Y + 54, 78, 24), "Compare", compared, "Mark on the map what this timeline does differently", Small))
                {
                    _other = compared ? null : t;
                    _comparedAt = Never;
                }
                string id = t.Id.ToString(CultureInfo.InvariantCulture);
                bool sure = _deleting.Asked == id;
                if (ui.Button(new Rect(row.Right - 70, row.Y + 54, 62, 24), sure ? "Really?" : "Delete", sure, sure ? "Click again to delete it for good" : null, Small))
                {
                    if (_deleting.Give(id)) delete = t;
                }
            }
            else _c.Text(_t.Text, "Open now", new(row.X + 12, row.Y + 58), Small, _t.Accent);
            _y += 90;
        }
        if (ui.Button(new Rect(_x - 4, _y, _width + 8, 30), "New run with other luck", tooltip: "Same start, next seed (R). Nothing is lost.", size: Body)) StartOver();
        _y += 38;
        if (_other is not null) ShowContrast(_other);
        ui.EndScroll("timelines", _y - top + 10);

        if (open is not null)
        {
            Lab.Open(open);
            FollowJumps();
        }
        if (delete is null) return;
        if (_other == delete) _other = null;
        Lab.Delete(delete);
        _deleting.Clear();
    }

    private void UpdateContrast(float seconds)
    {
        _sinceCompared += seconds;
        if (_other is null)
        {
            map.Contrast = null;
            return;
        }
        // Rebuilding the other world takes a few milliseconds, so not on every hour of a fast run.
        var now = (w.Tick, Lab.Revision);
        if (_comparedAt == now || _comparedAt != Never && !driver.Paused && _sinceCompared < 0.5f) return;
        (_comparedAt, _sinceCompared) = (now, 0);
        map.Contrast = Comparison.With(Lab, _other);
    }

    private void ShowHeadquarters(Command h)
    {
        Title(h.Name, _countries[h.Country], $"Headquarters, {w.Countries[h.Country].Name}");
        var own = w.Formations.Where(f => f.Command == h.Index).ToList();
        var below = w.Commands.Where(o => o.Superior == h.Index).ToList();
        bool commands = own.Exists(f => !f.Destroyed);
        if (commands && EditSection("headquarters", h.Def.Id)) return;
        CountryRow("Country", h.Country);
        if (h.Superior >= 0) HeadquartersRow("Under", w.Commands[h.Superior]);
        if (commands)
        {
            MeterRow("Aggression", h.Aggression, _t.Muted, "How thinly this commander is willing to cover the line to gather an attack.");
            Row("Odds wanted", $"{Fx.Times(h.AttackThreshold)} to 1");
        }
        else
        {
            Paragraph((own.Count > 0 ? "All its formations have been lost, so it plans nothing." : "It has no formations of its own, so it plans nothing.")
                + (below.Count > 0 ? " The commands below it work better together." : ""), _t.Muted);
        }

        if (below.Count > 0) Heading("Commands");
        foreach (var o in below) HeadquartersRow(null, o);
        if (h.Objectives.Count > 0) Heading("Objectives if ordered to attack");
        foreach (int r in h.Objectives) RegionRow(null, r);
        if (h.Sector.Count > 0) Heading("Sector");
        foreach (int r in h.Sector) RegionRow(null, r);

        if (own.Count > 0) Heading("Formations");
        foreach (var f in own) FormationRow(f);
        History(e => e.Kind == EventKind.AttackOrdered && e.Formations.Any(f => w.Formations[f].Command == h.Index));
    }

    private void HeadquartersRow(string? label, Command h)
    {
        if (label is not null) _c.Text(_t.Text, label, new(_x, _y), Body, _t.Muted);
        string name = _t.Text.Truncate(h.Name, Body, _width - (label is null ? 0 : 60));
        float at = label is null ? _x : _x + _width - _t.Text.Measure(name, Body);
        if (ui.Link(new(at, _y), name, Body, _t.Ink, _width)) Select(new Selection(SelectionKind.Headquarters, h.Index));
        _y += 22;
    }

    private void ShowContrast(Timeline other)
    {
        Heading("Compared with " + _t.Strong.Truncate($"'{other.Name}'", 16, _width - 112));
        if (map.Contrast is not { } c)
        {
            Paragraph($"That timeline has only been simulated to day {other.End / 24 + 1}. Open it and let it run to compare this hour.", _t.Muted);
            return;
        }
        Paragraph(c.FirstDifference is { } split ? $"The records first differ on {FullStamp(split)}." : "Nothing recorded so far is different.", _t.Muted);
        Paragraph(c.DifferentRegions.Count == 0 ? "The same countries hold every region." : $"{Count(c.DifferentRegions.Count, "region")} held by someone else there, ringed on the map in that country's colour.", _t.Muted);
        Space(6);
        _c.Text(_t.Text, "Here / there", new(_x, _y), Small, _t.Muted);
        _c.Text(_t.Text, "Regions", new(_x + _width - 100, _y), Small, _t.Muted, Align.Right);
        _c.Text(_t.Text, "Lost", new(_x + _width, _y), Small, _t.Muted, Align.Right);
        _y += 20;
        foreach (var n in c.Countries)
        {
            Dot(new(_x + 3, _y + 10), _countries[n.Country]);
            _c.Text(_t.Text, _t.Text.Truncate(w.Countries[n.Country].Name, Body, _width - 170), new(_x + 14, _y), Body, _t.Ink);
            _c.Text(_t.Text, $"{n.RegionsHere} / {n.RegionsThere}", new(_x + _width - 100, _y), Body, n.RegionsHere == n.RegionsThere ? _t.Muted : _t.Accent, Align.Right);
            _c.Text(_t.Text, $"{Thousands(n.CasualtiesHere)} / {Thousands(n.CasualtiesThere)}", new(_x + _width, _y), Body, n.CasualtiesHere == n.CasualtiesThere ? _t.Muted : _t.Ink, Align.Right);
            _y += 21;
        }
    }

    private static string Thousands(long n) => n < 1000 ? n.ToString(CultureInfo.InvariantCulture) : (n / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + "k";

    // ---- Changing the world -----------------------------------------------------------------

    /// <summary>Draws the edit button, and the editor when it is open. Returns true if the editor took the panel.</summary>
    private bool EditSection(string kind, string id)
    {
        if (ui.Button(new Rect(_x, _y, _width, 28), _editing ? "Done" : "Change something", _editing, _editing ? null : "Pauses, and lets you alter conditions. The simulation decides what follows.", Body))
        {
            _editing = !_editing;
            _drafts.Clear();
            if (_editing) driver.Paused = true;
        }
        _y += 38;
        if (!_editing) return false;
        if (!driver.Paused)
        {
            Paragraph("Pause to change conditions.", _t.Muted);
            return true;
        }
        Paragraph(Lab.Rewound ? "This hour already has a future. Your first change starts a new timeline and keeps this one." : "Each change is recorded and takes effect at this hour.", Lab.Rewound ? _t.Accent : _t.Muted);
        Space(8);
        if (kind == "relation")
        {
            EditRelation(id);
            return true;
        }
        foreach (var field in Interventions.FieldsOf(w, kind)) EditField(field, id);
        if (kind != "country") return true;
        EditMemberships(w.Countries[Selected.Index]);
        Heading("War and peace");
        int self = Selected.Index;
        foreach (var c in w.Countries)
        {
            if (c.Index == self) continue;
            bool war = w.Hostile(self, c.Index), allied = w.Friendly(self, c.Index);
            _c.Text(_t.Text, _t.Text.Truncate(c.Name, Body, _width - 190), new(_x, _y + 4), Body, _names[c.Index]);
            if (allied) _c.Text(_t.Text, "Allied", new(_x + _width, _y + 4), Body, _t.Muted, Align.Right);
            else
            {
                _c.Text(_t.Text, war ? "At war" : "At peace", new(_x + _width - 112, _y + 4), Body, _t.Muted, Align.Right);
                if (ui.Button(new Rect(_x + _width - 104, _y, 104, 26), war ? "Make peace" : "Declare war", size: Small)) Change("relation", $"{id}/{c.Def.Id}", "war", war ? 0 : 1);
            }
            _y += 32;
        }
        return true;
    }

    private void EditField(EditableField field, string id)
    {
        long value = Interventions.Read(w, field.Kind, id, field.Name);
        if (field.Max == Fx.One || field.Name == "attackThreshold")
        {
            // Shares move in whole percents, odds in tenths.
            long step = field.Max == Fx.One ? 100 : 1000, span = field.Max - field.Min;
            float share = (float)(value - field.Min) / span;
            bool done = ui.Slider(field.Name, new Rect(_x + 2, _y + 25, _width - 6, 6), ref share, _t.Muted);
            long chosen = Math.Clamp(((long)MathF.Round(share * span) + field.Min + step / 2) / step * step, field.Min, field.Max);
            if (!done && Math.Abs(chosen - value) < step) chosen = value;
            _c.Text(_t.Text, field.Label, new(_x, _y), Body, _t.Ink);
            _c.Text(_t.Text, field.Max == Fx.One ? Fx.Percent((int)chosen) : $"{Fx.Times((int)chosen)} to 1", new(_x + _width, _y), Body, chosen == value ? _t.Muted : _t.Accent, Align.Right);
            if (done && chosen != value) Change(field.Kind, id, field.Name, chosen);
            _y += 42;
            return;
        }
        _c.Text(_t.Text, field.Label, new(_x, _y + 5), Body, _t.Ink);
        string text = _drafts.GetValueOrDefault(field.Name, value.ToString(CultureInfo.InvariantCulture)), before = text;
        bool entered = ui.TextField(field.Name, new Rect(_x + _width - 146, _y, 90, 28), ref text, 12);
        // Text that matches the world is not an edit, and must keep following the world.
        if (text == value.ToString(CultureInfo.InvariantCulture)) _drafts.Remove(field.Name);
        else if (text != before) _drafts[field.Name] = text;
        bool changed = text != value.ToString(CultureInfo.InvariantCulture);
        if ((ui.Button(new Rect(_x + _width - 50, _y, 50, 28), "Set", changed, size: Small) || entered) && changed)
        {
            if (long.TryParse(text, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out long amount)) Change(field.Kind, id, field.Name, amount);
            else notify($"{field.Label} must be a whole number.");
            _drafts.Remove(field.Name);
        }
        _y += 38;
    }

    private void Change(string kind, string target, string field, long value)
    {
        string old = Lab.Current.Name;
        try
        {
            if (Lab.Intervene(kind, target, field, value) is { } branch) notify($"Started '{branch.Name}' from this hour. '{old}' is kept as it was.");
        }
        catch (ArgumentException e)
        {
            notify(e.Message);
        }
    }
}
