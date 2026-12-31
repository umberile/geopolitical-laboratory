using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Game;

internal enum MapLayer { Control, Terrain, Supply, Intelligence, Relations }

internal enum SelectionKind { None, Region, Formation, Country, Headquarters, Event, Wing, Relation }

internal readonly record struct Selection(SelectionKind Kind, int Index)
{
    public static readonly Selection None = new(SelectionKind.None, -1);
    public bool Is(SelectionKind kind, int index) => Kind == kind && Index == index;
}

/// <summary>
/// Draws the theater: land, borders, front lines, formations and battles. Reads the world and
/// never changes it.
/// </summary>
internal sealed class MapView
{
    private readonly World _w;
    private readonly MapGeometry _geometry;
    private readonly Font _text, _strong;
    private readonly Color _water, _land, _ink, _accent;
    private readonly Color[] _countries;
    private readonly Vector2[] _shown;
    private readonly long _averagePower;
    private readonly List<Rect> _names = [];
    private readonly List<(Rect Area, int Formation)> _counters = [];
    private float _time;

    public MapView(World w, MapGeometry geometry, Font text, Font strong)
    {
        _w = w;
        _geometry = geometry;
        _text = text;
        _strong = strong;
        var style = w.Scenario.Presentation;
        _water = Color.Parse(style.Water);
        _land = Color.Parse(style.Land);
        _ink = Color.Parse(style.Ink);
        _accent = Color.Parse(style.Accent);
        _countries = w.Countries.Select(c => Color.Parse(c.Def.Color)).ToArray();
        _shown = new Vector2[w.Formations.Length];
        Array.Fill(_shown, new Vector2(float.NaN));
        _averagePower = Math.Max(1, w.Formations.Length == 0 ? 1 : w.Formations.Sum(f => CombatModel.BasePower(w, f, false)) / w.Formations.Length);
    }

    public Camera2D Camera { get; } = new();
    public MapLayer Layer { get; set; }
    /// <summary>Whose supply network or intelligence picture the layer shows.</summary>
    public int Perspective { get; set; }

    /// <summary>Another timeline to mark differences against, or null.</summary>
    public Comparison? Contrast { get; set; }

    public Rect Bounds => _geometry.Bounds;

    /// <summary>Puts counters straight into place after a jump in time, instead of letting them glide.</summary>
    public void Snap() => Array.Fill(_shown, new Vector2(float.NaN));

    /// <summary>What lies under the pointer, counters first.</summary>
    public Selection Pick(Vector2 screen)
    {
        for (int i = _counters.Count - 1; i >= 0; i--)
        {
            if (_counters[i].Area.Contains(screen)) return new Selection(SelectionKind.Formation, _counters[i].Formation);
        }
        int region = _geometry.RegionAt(Camera.ToWorld(screen));
        return region < 0 ? Selection.None : new Selection(SelectionKind.Region, region);
    }

    public Vector2 WorldPosition(Selection s) => s.Kind switch
    {
        SelectionKind.Region => _geometry.Regions[s.Index].Center,
        SelectionKind.Formation => _geometry.Regions[_w.Formations[s.Index].Location].Center,
        SelectionKind.Wing => _geometry.Regions[_w.Wings[s.Index].Base].Center,
        SelectionKind.Event when _w.Events.All[s.Index].Regions is { Count: > 0 } places => _geometry.Regions[places[0]].Center,
        _ => Camera.Center,
    };

    public void Draw(Canvas c, Selection selection, float seconds)
    {
        _time += seconds;
        c.Clear(_water);
        DrawGraticule(c);
        DrawWaterLines(c);
        DrawBackdrop(c);
        DrawLand(c);
        DrawRivers(c);
        DrawTerrainMarks(c);
        DrawDevastation(c);
        if (Layer == MapLayer.Supply) DrawSupplyRoutes(c);
        DrawBorders(c);
        DrawContrast(c);
        DrawSelection(c, selection);
        DrawAttacks(c);
        DrawMission(c, selection);
        DrawNames(c);
        DrawBases(c, selection);
        if (Layer == MapLayer.Intelligence) DrawEstimates(c);
        DrawCounters(c, selection, 1 - MathF.Exp(-12 * seconds));
        DrawBattles(c);
        DrawStrikes(c);
    }

    private Vector2[] Project(ReadOnlySpan<Vector2> world)
    {
        var result = new Vector2[world.Length];
        for (int i = 0; i < world.Length; i++) result[i] = Camera.ToScreen(world[i]);
        return result;
    }

    // ---- Base map ---------------------------------------------------------------------------

    private void DrawGraticule(Canvas c)
    {
        const float step = 500; // 50 km
        var from = Camera.ToWorld(default);
        var to = Camera.ToWorld(c.Size);
        var ink = _ink.WithAlpha(0.045f);
        for (float x = MathF.Floor(from.X / step) * step; x < to.X; x += step)
        {
            float sx = Camera.ToScreen(new(x, 0)).X;
            c.FillRect(new Rect(sx, 0, 1 / c.Scale, c.Size.Y), ink);
        }
        for (float y = MathF.Floor(from.Y / step) * step; y < to.Y; y += step)
        {
            float sy = Camera.ToScreen(new(0, y)).Y;
            c.FillRect(new Rect(0, sy, c.Size.X, 1 / c.Scale), ink);
        }
    }

    /// <summary>Echoes of the shoreline, as on engraved charts.</summary>
    private void DrawWaterLines(Canvas c)
    {
        var tint = _water.Mix(_ink, 0.5f);
        // Wide strokes would fold over themselves on a small, detailed coast.
        float width = Math.Min(1, Camera.Zoom / 0.136f);
        foreach (var coast in _geometry.Coasts)
        {
            var line = Project(coast);
            c.Polyline(line, tint.WithAlpha(0.05f), 40 * width, closed: true);
            c.Polyline(line, tint.WithAlpha(0.07f), 24 * width, closed: true);
            c.Polyline(line, tint.WithAlpha(0.10f), 11 * width, closed: true);
        }
    }

    private void DrawLand(Canvas c)
    {
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            var shape = _geometry.Regions[i];
            var color = LandColor(_w.Regions[i]);
            c.FillTriangles(Project(shape.Ring), shape.Triangles, color);
            foreach (var island in shape.Islands)
            {
                var ring = Project(island.Ring);
                c.FillTriangles(ring, island.Triangles, color);
                c.Polyline(ring, _ink.WithAlpha(0.45f), 1.2f, closed: true);
            }
        }
    }

    /// <summary>Land beyond the theater, dim enough to read as outside it.</summary>
    private void DrawBackdrop(Canvas c)
    {
        var color = _water.Mix(_land, 0.55f);
        foreach (var patch in _geometry.Backdrop)
        {
            var ring = Project(patch.Ring);
            c.FillTriangles(ring, patch.Triangles, color);
            c.Polyline(ring, _ink.WithAlpha(0.12f), 1, closed: true);
        }
    }

    private void DrawRivers(Canvas c)
    {
        var tint = Color.Parse("#4E7F95").WithAlpha(0.42f);
        float width = Math.Clamp(Camera.Zoom * 12, 1, 3);
        foreach (var river in _geometry.Rivers) c.Polyline(Project(river), tint, width);
    }

    /// <summary>Allies in green, others from calm to crisis, and enemies in red.</summary>
    private Color RelationColor(int country)
    {
        if (country == Perspective) return _land.Mix(_countries[country], 0.6f);
        if (_w.Hostile(Perspective, country)) return Foe;
        return _w.Friendly(Perspective, country) ? Ally : Strained(_w.Tension(Perspective, country));
    }

    private Color Ally => _land.Mix(Color.Parse("#5F9E6E"), 0.45f);
    private Color Foe => _land.Mix(Color.Parse("#C0392B"), 0.75f);
    private Color Strained(int tension) => _land.Mix(Color.Parse("#8A8F98"), 0.25f).Mix(Color.Parse("#E08A2E"), Math.Min(1, tension / 7000f) * 0.75f);

    /// <summary>What the colours of the relations map mean.</summary>
    public (string Label, Color Color)[] RelationLegend => [("Ally", Ally), ("Calm", Strained(0)), ("Tense", Strained(3500)), ("Crisis", Strained(7000)), ("At war", Foe)];

    private Color LandColor(Region r)
    {
        var control = _countries[r.Controller];
        switch (Layer)
        {
            case MapLayer.Terrain:
                var hue = r.Def.Terrain switch
                {
                    Terrain.Forest => Color.Parse("#2F4A3A"),
                    Terrain.Hills => Color.Parse("#5A5039"),
                    Terrain.Mountains => Color.Parse("#6B6660"),
                    Terrain.Urban => Color.Parse("#5B4B52"),
                    Terrain.Marsh => Color.Parse("#31504F"),
                    _ => Color.Parse("#46503C"),
                };
                return hue.Mix(control, 0.10f);
            case MapLayer.Supply:
                if (!_w.Friendly(Perspective, r.Controller)) return _land.Mix(Color.Black, 0.3f);
                int reach = _w.Countries[Perspective].SupplyReach[r.Index];
                return reach == 0 ? Color.Parse("#5A2B28") : Color.Parse("#3B3326").Mix(Color.Parse("#7FA36B"), reach / 10_000f);
            case MapLayer.Relations:
                return RelationColor(r.Controller);
            case MapLayer.Intelligence:
                bool enemy = _w.Hostile(Perspective, r.Controller);
                float age = Math.Min(1, Age(r.Index) / 240f);
                return enemy ? _land.Mix(control, 0.50f - 0.40f * age) : _land.Mix(control, 0.22f);
            default:
                // Occupied land leans toward the occupier but keeps a trace of its owner.
                var tint = r.Controller == r.Owner ? control : control.Mix(_countries[r.Owner], 0.18f);
                return _land.Mix(tint, r.Controller == r.Owner ? 0.42f : 0.52f);
        }
    }

    private void DrawTerrainMarks(Canvas c)
    {
        float unit = Math.Clamp(Camera.Zoom * 26, 2.4f, 9);
        var ink = _ink.WithAlpha(Layer == MapLayer.Terrain ? 0.42f : 0.17f);
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            var terrain = _w.Regions[i].Def.Terrain;
            foreach (var (world, turn) in _geometry.Regions[i].TerrainMarks)
            {
                var p = Camera.ToScreen(world);
                switch (terrain)
                {
                    case Terrain.Forest:
                        c.FillTriangle(p + new Vector2(0, -unit), p + new Vector2(unit * 0.62f, unit * 0.5f), p + new Vector2(-unit * 0.62f, unit * 0.5f), ink);
                        break;
                    case Terrain.Hills:
                        c.Polyline([p + new Vector2(-unit, unit * 0.4f), p + new Vector2(-unit * 0.4f, -unit * 0.3f), p + new Vector2(unit * 0.4f, -unit * 0.3f), p + new Vector2(unit, unit * 0.4f)], ink, 1);
                        break;
                    case Terrain.Mountains:
                        c.Polyline([p + new Vector2(-unit, unit * 0.7f), p + new Vector2(0, -unit * 0.9f), p + new Vector2(unit, unit * 0.7f)], ink, 1.3f);
                        c.Line(p + new Vector2(0, -unit * 0.9f), p + new Vector2(unit * 0.25f, unit * 0.4f), ink, 1);
                        break;
                    case Terrain.Marsh:
                        c.Line(p + new Vector2(-unit, 0), p + new Vector2(unit, 0), ink, 1);
                        c.Line(p + new Vector2(-unit * 0.5f, unit * 0.5f), p + new Vector2(unit * 0.5f, unit * 0.5f), ink, 1);
                        break;
                    case Terrain.Urban:
                        float s = unit * (0.35f + turn * 0.4f);
                        c.FillRect(new Rect(p.X - s, p.Y - s, s * 2, s * 1.6f), ink);
                        break;
                }
            }
        }
    }

    private void DrawBorders(Canvas c)
    {
        foreach (var b in _geometry.Borders)
        {
            var line = Project(b.Points);
            if (b.B < 0)
            {
                c.Polyline(line, _ink.WithAlpha(0.45f), 1.2f);
                continue;
            }
            int a = _w.Regions[b.A].Controller, z = _w.Regions[b.B].Controller;
            if (b.River) c.Polyline(line, Color.Parse("#4E7F95").WithAlpha(0.8f), 3.5f);
            if (_w.Hostile(a, z)) continue; // Front lines go on top, below.
            if (a == z) c.Polyline(line, _ink.WithAlpha(b.River ? 0.05f : 0.16f), 1);
            else c.Polyline(line, _ink.WithAlpha(0.5f), 1.6f);
        }
        foreach (var b in _geometry.Borders)
        {
            if (b.B < 0) continue;
            int a = _w.Regions[b.A].Controller, z = _w.Regions[b.B].Controller;
            if (!_w.Hostile(a, z)) continue;
            var line = Project(b.Points);
            var sideA = new Vector2[line.Length];
            var sideB = new Vector2[line.Length];
            for (int i = 0; i < line.Length; i++)
            {
                sideA[i] = line[i] + b.Normals[i] * 3.6f;
                sideB[i] = line[i] - b.Normals[i] * 3.6f;
            }
            c.Polyline(line, Color.Black.WithAlpha(0.55f), 11);
            c.Polyline(sideA, _countries[a].Mix(Color.White, 0.25f), 3.6f);
            c.Polyline(sideB, _countries[z].Mix(Color.White, 0.25f), 3.6f);
        }
    }

    private void DrawSupplyRoutes(Canvas c)
    {
        foreach (var road in _w.Connections)
        {
            if (!_w.CanEnterFreely(Perspective, road.A) || !_w.CanEnterFreely(Perspective, road.B)) continue;
            float width = Math.Clamp(road.Def.Capacity / 2600f, 0.8f, 4.5f);
            int condition = (_w.Regions[road.A].Infrastructure + _w.Regions[road.B].Infrastructure) / 2;
            c.Line(Camera.ToScreen(_geometry.Regions[road.A].Center), Camera.ToScreen(_geometry.Regions[road.B].Center),
                CounterArt.Condition(condition).WithAlpha(0.5f), width);
        }
    }

    /// <summary>Rings each region that someone else holds in the other timeline, in that holder's colour.</summary>
    private void DrawContrast(Canvas c)
    {
        if (Contrast is null) return;
        foreach (int region in Contrast.DifferentRegions)
        {
            var center = _geometry.Regions[region].Center;
            var ring = Project([.. _geometry.Regions[region].Ring.Select(p => Vector2.Lerp(p, center, 0.09f))]);
            c.Polyline(ring, Color.Black.WithAlpha(0.6f), 7, closed: true);
            c.Polyline(ring, _countries[Contrast.ControllersThere[region]].Mix(Color.White, 0.35f), 4, closed: true);
        }
    }

    private void DrawSelection(Canvas c, Selection s)
    {
        IReadOnlyList<int> regions = s.Kind switch
        {
            SelectionKind.Region => [s.Index],
            SelectionKind.Event => _w.Events.All[s.Index].Regions,
            _ => [],
        };
        foreach (int region in regions) c.Polyline(Project(_geometry.Regions[region].Ring), _accent, 2.5f, closed: true);
    }

    private void DrawNames(Canvas c)
    {
        float size = Math.Clamp(Camera.Zoom * 82, 9, 20);
        bool crowded = Camera.Zoom < 0.085f;
        _names.Clear();
        // Where names would overlap, the more important place keeps its name and the other shows it closer up.
        foreach (var r in _w.Regions.OrderByDescending(r => r.Def.Capital).ThenByDescending(r => r.Def.Population).ThenBy(r => r.Index))
        {
            if (crowded && !r.Def.Capital) continue;
            var at = LabelAnchor(r.Index);
            var font = r.Def.Capital ? _strong : _text;
            string name = r.Def.Capital ? r.Name.ToUpperInvariant() : r.Name;
            float tracking = r.Def.Capital ? size * 0.08f : 0;
            float width = font.Measure(name, size, tracking);
            var room = new Rect(at.X - width / 2 - size * 0.9f, at.Y - size * 0.8f, width + size * 1.1f, size * 1.5f);
            if (_names.Exists(n => n.X < room.X + room.Width && room.X < n.X + n.Width && n.Y < room.Y + room.Height && room.Y < n.Y + n.Height))
            {
                if (r.Def.DepotCapacity == 0) continue;
                width = 0; // The depot still shows, without the name.
            }
            else
            {
                _names.Add(room);
                var top = new Vector2(at.X, at.Y - size * 0.7f);
                c.Text(font, name, top + new Vector2(1, 1), size, Color.Black.WithAlpha(0.6f), Align.Center, tracking);
                c.Text(font, name, top, size, _ink.WithAlpha(0.88f), Align.Center, tracking);
            }

            if (r.Def.DepotCapacity > 0)
            {
                // Depot: a small crate to the left of the name.
                float box = size * 0.55f;
                var crate = new Rect(at.X - width / 2 - box - 5, at.Y - box * 0.55f, box, box);
                bool usable = r.Controller == r.Owner;
                c.StrokeRect(crate, usable ? _accent : _ink.WithAlpha(0.4f), 1.4f);
                if (usable) c.FillRect(crate.Inset(box * 0.28f), _accent);
            }
        }
    }

    private Vector2 LabelAnchor(int region) => Camera.ToScreen(_geometry.Regions[region].Center) - new Vector2(0, Math.Clamp(Camera.Zoom * 120, 12, 46));

    // ---- Air power and nuclear weapons ------------------------------------------------------

    private void DrawBases(Canvas c, Selection s)
    {
        if (_w.Wings.IsEmpty || Camera.Zoom < 0.09f) return;
        float size = Math.Clamp(Camera.Zoom * 34, 5, 10);
        foreach (var group in _w.Wings.Where(a => !a.Destroyed && (Layer != MapLayer.Intelligence || !_w.Hostile(Perspective, a.Country))).GroupBy(a => a.Base))
        {
            // A row of aircraft above the name, one for each wing.
            var wings = group.ToList();
            var at = LabelAnchor(group.Key) - new Vector2((wings.Count - 1) * size * 1.2f, size * 2.1f);
            foreach (var a in wings)
            {
                bool chosen = s.Is(SelectionKind.Wing, a.Index) || s.Is(SelectionKind.Country, a.Country);
                CounterArt.Plane(c, at + new Vector2(1, 1.5f), size, Color.Black.WithAlpha(0.5f));
                CounterArt.Plane(c, at, size, chosen ? Color.White : _countries[a.Country].Mix(Color.White, 0.45f));
                at.X += size * 2.4f;
            }
        }
    }

    private void DrawMission(Canvas c, Selection s)
    {
        if (s.Kind != SelectionKind.Wing || _w.Wings[s.Index] is not { Target: >= 0, Destroyed: false } a) return;
        c.DashedLine(Camera.ToScreen(_geometry.Regions[a.Base].Center), Camera.ToScreen(_geometry.Regions[a.Target].Center), _ink.WithAlpha(0.85f), 2, 5, 5);
    }

    private void DrawDevastation(Canvas c)
    {
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            int hurt = _w.Regions[i].Devastation;
            if (hurt == 0) continue;
            var shape = _geometry.Regions[i];
            c.FillTriangles(Project(shape.Ring), shape.Triangles, Color.Parse("#17110F").WithAlpha(0.30f + 0.5f * hurt / 10_000f));
            float size = Math.Clamp(Camera.Zoom * 22, 1.2f, 6);
            // Fainter from afar, where the marks run together.
            var ember = Color.Parse("#C8552E").WithAlpha(0.12f + 0.33f * Math.Min(1, size / 6));
            foreach (var (world, _) in shape.TerrainMarks)
            {
                var p = Camera.ToScreen(world);
                c.Line(p - new Vector2(size, size), p + new Vector2(size, size), ember, 1.4f);
                c.Line(p - new Vector2(size, -size), p + new Vector2(size, -size), ember, 1.4f);
            }
        }
    }

    /// <summary>A ring that spreads over each nuclear strike of the last two days.</summary>
    private void DrawStrikes(Canvas c)
    {
        var events = _w.Events.All;
        for (int i = events.Count - 1; i >= 0 && _w.Tick - events[i].Tick < 48; i--)
        {
            if (events[i].Kind != Simulation.Events.EventKind.NuclearStrike) continue;
            float age = (_w.Tick - events[i].Tick) / 48f, radius = Math.Clamp(Camera.Zoom * 250, 20, 90) * (0.4f + age * 0.6f);
            foreach (int region in events[i].Regions) c.StrokeEllipse(Camera.ToScreen(_geometry.Regions[region].Center), radius, radius, Color.Parse("#FFD9A0").WithAlpha(1 - age), 4);
        }
    }

    // ---- Forces -----------------------------------------------------------------------------

    private bool Visible(Formation f) =>
        Layer != MapLayer.Intelligence || !_w.Hostile(Perspective, f.Country);

    private void DrawCounters(Canvas c, Selection selection, float ease)
    {
        _counters.Clear();
        float scale = Math.Clamp(Camera.Zoom * 5.2f, 0.62f, 1.7f);
        var size = CounterArt.Size * scale;
        bool labelled = scale > 1f;
        var gap = new Vector2(4, labelled ? 15 : 4) * scale;

        foreach (var group in _w.Formations.Where(f => !f.Destroyed && Visible(f)).GroupBy(f => f.Location))
        {
            var units = group.OrderBy(f => f.Country).ThenBy(f => f.Index).ToList();
            int columns = units.Count <= 1 ? 1 : units.Count <= 4 ? 2 : 3;
            var origin = Camera.ToScreen(_geometry.Regions[group.Key].Center);
            for (int i = 0; i < units.Count; i++)
            {
                var f = units[i];
                int row = i / columns, inRow = Math.Min(columns, units.Count - row * columns);
                var slot = origin + new Vector2((i % columns - (inRow - 1) / 2f) * (size.X + gap.X), row * (size.Y + gap.Y) + size.Y * 0.35f);
                if (f.NextRegion >= 0)
                {
                    int length = _w.ConnectionBetween(f.Location, f.NextRegion)!.Def.LengthKm * 1000;
                    var goal = Camera.ToScreen(_geometry.Regions[f.NextRegion].Center);
                    slot = Vector2.Lerp(slot, goal, 0.9f * f.ProgressMeters / length);
                }
                // Ease in map space, so counters glide between hours but never lag a moving camera.
                var world = Camera.ToWorld(slot);
                _shown[f.Index] = float.IsNaN(_shown[f.Index].X) ? world : Vector2.Lerp(_shown[f.Index], world, ease);
                var at = Camera.ToScreen(_shown[f.Index]);
                var area = new Rect(at.X - size.X / 2, at.Y - size.Y / 2, size.X, size.Y);
                bool chosen = selection.Is(SelectionKind.Formation, f.Index) || f.Command >= 0 && selection.Is(SelectionKind.Headquarters, f.Command);
                if (chosen && f.Order.Kind != OrderKind.Hold) DrawRoute(c, f, at);
                CounterArt.Draw(c, area, f, _countries[f.Country], chosen, dimmed: false);
                if (labelled)
                {
                    c.Text(_strong, f.Def.ShortName, new(at.X, area.Y - 13 * scale / 1.15f), 10 * scale, _ink, Align.Center);
                }
                _counters.Add((area, f.Index));
            }
        }
    }

    private void DrawRoute(Canvas c, Formation f, Vector2 from)
    {
        if (f.Order.Target < 0) return;
        int at = f.Location;
        var previous = from;
        for (int hops = 0; at != f.Order.Target && hops < _w.Regions.Length; hops++)
        {
            int next = f.Order.Kind == OrderKind.Attack ? f.Order.Target : Simulation.Core.PathFinder.NextHop(_w, f.Country, at, f.Order.Target);
            if (next < 0) return;
            var to = Camera.ToScreen(_geometry.Regions[next].Center);
            c.DashedLine(previous, to, _ink.WithAlpha(0.85f), 2, 8, 6);
            previous = to;
            at = next;
        }
    }

    private void DrawAttacks(Canvas c)
    {
        var arrows = _w.Formations
            .Where(f => !f.Destroyed && f.Order.Kind == OrderKind.Attack && Visible(f))
            .GroupBy(f => (f.Country, f.Location, f.Order.Target));
        foreach (var g in arrows)
        {
            var from = Camera.ToScreen(_geometry.Regions[g.Key.Location].Center);
            var to = Camera.ToScreen(_geometry.Regions[g.Key.Target].Center);
            var tip = Vector2.Lerp(from, to, 0.74f);
            from = Vector2.Lerp(from, to, 0.16f);
            var along = Vector2.Normalize(to - from);
            var side = new Vector2(-along.Y, along.X);
            float width = Math.Clamp(4 + g.Count() * 3, 6, 18) * Math.Clamp(Camera.Zoom * 6.5f, 0.7f, 1.8f);
            var color = _countries[g.Key.Country].Mix(Color.White, 0.2f).WithAlpha(0.82f);
            var neck = tip - along * width * 1.5f;
            c.FillTriangles(
                [from + side * width * 0.2f, neck + side * width * 0.5f, neck - side * width * 0.5f, from - side * width * 0.2f],
                [0, 1, 2, 0, 2, 3], color);
            c.FillTriangle(neck + side * width * 1.1f, tip, neck - side * width * 1.1f, color);
        }
    }

    private void DrawBattles(Canvas c)
    {
        foreach (var b in _w.Battles)
        {
            if (Layer == MapLayer.Intelligence && !b.Attackers.Concat(b.Defenders).Any(i => _w.Friendly(Perspective, _w.Formations[i].Country))) continue;
            float scale = Math.Clamp(Camera.Zoom * 6.2f, 0.7f, 1.5f);
            var at = LabelAnchor(b.Region) - new Vector2(0, 24 * scale);
            float pulse = 0.5f + 0.5f * MathF.Sin(_time * 4 + b.Id);
            c.FillEllipse(at, (13 + pulse * 5) * scale, (13 + pulse * 5) * scale, _accent.WithAlpha(0.16f));
            Burst(c, at, 9 * scale, _accent);

            // Split bar: attacking power on the left, defending on the right.
            float share = (float)((double)b.AttackPower / (b.AttackPower + b.DefensePower));
            var bar = new Rect(at.X - 22 * scale, at.Y + 11 * scale, 44 * scale, 4 * scale);
            var attacker = _countries[_w.Formations[b.Attackers[0]].Country];
            var defender = _countries[_w.Formations[b.Defenders[0]].Country];
            c.FillRect(bar.Inset(-1), Color.Black.WithAlpha(0.7f));
            c.FillRect(bar, defender.Mix(Color.White, 0.2f));
            c.FillRect(bar with { Width = bar.Width * share }, attacker.Mix(Color.White, 0.2f));
        }
    }

    private static void Burst(Canvas c, Vector2 at, float radius, Color color)
    {
        const int points = 8;
        Span<Vector2> star = stackalloc Vector2[points * 2 + 1];
        Span<int> triangles = stackalloc int[points * 2 * 3];
        star[0] = at;
        for (int i = 0; i < points * 2; i++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * i / (points * 2));
            star[i + 1] = at + new Vector2(cos, sin) * (i % 2 == 0 ? radius : radius * 0.5f);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % (points * 2) + 1;
        }
        c.FillTriangles(star, triangles, color);
    }

    /// <summary>Hours since the chosen country last had news of a hostile region.</summary>
    private long Age(int region) => _w.Countries[Perspective].EstimateTick[region] is var seen and >= 0 ? _w.Tick - seen : 0;

    /// <summary>What the chosen country believes, in divisions, fading as reports age.</summary>
    private void DrawEstimates(Canvas c)
    {
        var country = _w.Countries[Perspective];
        float size = Math.Clamp(Camera.Zoom * 95, 10, 22);
        for (int r = 0; r < _w.Regions.Length; r++)
        {
            if (!_w.Hostile(Perspective, _w.Regions[r].Controller)) continue;
            long days = Age(r) / 24;
            float divisions = (float)country.EnemyEstimate[r] / _averagePower;
            var at = Camera.ToScreen(_geometry.Regions[r].Center);
            float fade = 1 - Math.Min(0.6f, days / 15f);
            c.Text(_strong, divisions < 0.05f ? "none seen" : $"≈ {divisions:F1} div", at, size, _ink.WithAlpha(fade), Align.Center);
            if (days > 0) c.Text(_text, days == 1 ? "1 day old" : $"{days} days old", at + new Vector2(0, size * 1.2f), size * 0.75f, _ink.WithAlpha(0.65f * fade), Align.Center);
        }
    }
}
