using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Core;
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
/// Draws the world as it looks from above, and on it who holds what: borders, front lines, armies
/// and battles. Reads the simulation and never changes it.
/// </summary>
internal sealed class MapView
{
    private readonly World _w;
    private readonly MapGeometry _geometry;
    private readonly Font _text, _strong;
    private readonly Relief _relief;
    private readonly Realms _realms;
    private readonly Color[] _countries;
    private readonly Vector2[] _shown;
    private readonly Vector2[][] _rings;
    private readonly long _averagePower;
    private readonly float _regionSpan;
    // What is arranged so that nothing covers anything else. Positions are world positions times the zoom.
    private readonly List<(Rect Room, Vector2 At, Region Region, float Size)> _names = [];
    /// <summary>Depots of places whose name finds no room. They show without it.</summary>
    private readonly List<(Vector2 At, Region Region, float Size)> _bareDepots = [];
    private readonly List<(Rect Room, Vector2 At, int Country, float Size, float Fade)> _countryNames = [];
    private readonly List<(Rect Room, Vector2 At, string Text, int Region, float Size)> _reports = [];
    private readonly Dictionary<int, Vector2> _namedAt = [];
    private readonly Crowd _crowd = new();
    private List<Marker> _markers = [];
    /// <summary>The mark each formation is part of.</summary>
    private readonly Dictionary<int, Marker> _standing = [];
    private static readonly (long, float, MapLayer, int, int, object?) Never = (-1, 0, default, 0, 0, null);
    private (long Tick, float Zoom, MapLayer Layer, int Perspective, int Events, object? Realms) _arranged = Never;
    private float _sinceArranged;
    // What can be clicked, where it was last drawn.
    private readonly List<(Rect Area, List<int> Formations)> _counters = [];
    private readonly List<(Vector2 At, float Radius, List<Battle> Battles)> _fights = [];
    private float _time;
    private Vector2 _size;

    public MapView(World w, Landscape land, Font text, Font strong)
    {
        _w = w;
        _text = text;
        _strong = strong;
        _geometry = land.Geometry;
        _relief = land.Relief;
        _realms = new Realms(_geometry);
        _realms.Update(w);
        _rings = new Vector2[w.Regions.Length][];
        _countries = w.Countries.Select(c => Color.Parse(c.Def.Color)).ToArray();
        _shown = new Vector2[w.Formations.Length];
        Array.Fill(_shown, new Vector2(float.NaN));
        // The width of an ordinary region. How large it is on the screen decides how much detail fits.
        var spans = _geometry.Regions.Select(r => Span(r.Ring)).Order().ToArray();
        _regionSpan = spans[spans.Length / 2];
        _averagePower = Math.Max(1, w.Formations.Length == 0 ? 1 : w.Formations.Sum(f => CombatModel.BasePower(w, f, false)) / w.Formations.Length);
    }

    public Camera2D Camera { get; } = new();
    public MapLayer Layer { get; set; }
    /// <summary>Whose supply network or intelligence picture the layer shows.</summary>
    public int Perspective { get; set; }

    /// <summary>Another timeline to mark differences against, or null.</summary>
    public Comparison? Contrast { get; set; }

    public Rect Bounds => _geometry.Bounds;

    /// <summary>Waits until the borders shown are those of the present hour.</summary>
    public void CatchUp() => _realms.Update(_w, wait: true);

    /// <summary>Puts counters straight into place after a jump in time, instead of letting them glide.</summary>
    public void Snap()
    {
        Array.Fill(_shown, new Vector2(float.NaN));
        _crowd.Forget();
        _arranged = Never;
    }

    /// <summary>
    /// What lies under the pointer: fights and counters first. Clicking one that stands for several
    /// again goes through them one by one.
    /// </summary>
    public Selection Pick(Vector2 screen, Selection current)
    {
        if (FightAt(screen) is { } fight)
        {
            int open = current.Kind == SelectionKind.Region ? fight.FindIndex(b => b.Region == current.Index) : -1;
            return new Selection(SelectionKind.Region, fight[(open + 1) % fight.Count].Region);
        }
        if (CounterAt(screen) is { } group)
        {
            int chosen = current.Kind == SelectionKind.Formation ? group.IndexOf(current.Index) : -1;
            return new Selection(SelectionKind.Formation, group[(chosen + 1) % group.Count]);
        }
        int region = _geometry.RegionAt(Camera.ToWorld(screen));
        return region < 0 ? Selection.None : new Selection(SelectionKind.Region, region);
    }

    private List<Battle>? FightAt(Vector2 screen) => _fights.FindLast(f => Vector2.Distance(f.At, screen) <= f.Radius + 1
        || f.Battles.Count > 1 && CounterArt.NumberArea(_strong, new Rect(f.At.X, f.At.Y, 0, 0).Inset(-f.Radius), f.Battles.Count).Contains(screen)).Battles;

    private List<int>? CounterAt(Vector2 screen) => _counters.FindLast(c => c.Area.Contains(screen)).Formations;

    /// <summary>What the fight or counter under the pointer stands for, or null if there is none.</summary>
    public string? Describe(Vector2 screen)
    {
        if (FightAt(screen) is { } fight)
        {
            string places = string.Join(", ", fight.Take(5).Select(b => _w.Regions[b.Region].Name)) + (fight.Count > 5 ? " and more" : "");
            return fight.Count == 1 ? $"Battle for {places}" : $"{fight.Count} battles: {places}. Click again for the next one, or zoom in.";
        }
        if (CounterAt(screen) is not { } group) return null;
        var units = group.ConvertAll(i => _w.Formations[i]);
        string country = _w.Countries[units[0].Country].Name;
        string state = $"Organization {Fx.Percent((int)units.Average(f => f.Organization))}, supply {Label(units.Max(f => f.Supply))}";
        return units.Count == 1 ? $"{units[0].Name}, {country}. {units[0].Template.Name}. {state}."
            : $"{units.Count} formations of {country}. {state} at worst. Click again for the next one, or zoom in.";
    }

    private static string Label(SupplyStatus s) => s == SupplyStatus.CutOff ? "cut off" : s.ToString().ToLowerInvariant();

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
        _size = c.Size;
        _realms.Update(_w);
        for (int i = 0; i < _rings.Length; i++) _rings[i] = Project(_geometry.Regions[i].Ring);
        c.Clear(Look.DeepSea);
        c.Draw(_relief.Sea, OnScreen(_relief.Whole));
        DrawBackdrop(c);
        DrawLand(c);
        DrawRivers(c);
        DrawTerrainMarks(c);
        DrawHolders(c);
        DrawDevastation(c);
        if (Layer == MapLayer.Supply) DrawSupplyRoutes(c);
        DrawBorders(c);
        DrawContrast(c);
        DrawSelection(c, selection);
        _sinceArranged += seconds;
        Arrange();
        DrawCountryNames(c);
        DrawAttacks(c);
        DrawMission(c, selection);
        DrawBases(c, selection);
        DrawNames(c);
        DrawChosenName(c, selection);
        DrawEstimates(c);
        // Armies and fights stand on top of everything written, and what glows or leads to them below them.
        foreach (var m in _markers) if (m.Country < 0) CounterArt.Glow(c, m.At + Shift, m.Radius, Pulse(m));
        DrawRoutes(c, selection);
        DrawCounters(c, selection, 1 - MathF.Exp(-12 * seconds));
        DrawBattles(c);
        DrawStrikes(c);
    }

    private float Pulse(Marker fight) => 0.5f + 0.5f * MathF.Sin(_time * 4 + fight.Members[0]);

    /// <summary>Whether something this large at a place on the screen can be seen at all.</summary>
    private bool InView(Vector2 at, float reach) => new Rect(0, 0, _size.X, _size.Y).Inset(-reach).Contains(at);

    private Vector2[] Project(ReadOnlySpan<Vector2> world)
    {
        var result = new Vector2[world.Length];
        for (int i = 0; i < world.Length; i++) result[i] = Camera.ToScreen(world[i]);
        return result;
    }

    private Rect OnScreen(Rect world)
    {
        var at = Camera.ToScreen(new(world.X, world.Y));
        return new Rect(at.X, at.Y, world.Width * Camera.Zoom, world.Height * Camera.Zoom);
    }

    /// <summary>1 when the whole theater of an ordinary window is in view, and more when closer.</summary>
    private float Nearness => Camera.Zoom / 0.05f;

    /// <summary>How wide an ordinary region is on the screen.</summary>
    private float Room => _regionSpan * Camera.Zoom;

    private static float Span(Vector2[] ring) => MathF.Sqrt(Math.Abs(Polygon.SignedArea(ring)));

    /// <summary>From the arranged map, which stays put when the view is moved, to the screen.</summary>
    private Vector2 Shift => Camera.Viewport.Center - Camera.Center * Camera.Zoom;

    // ---- Base map ---------------------------------------------------------------------------

    /// <summary>Land where nothing can happen, in quieter colours, fading out where it is no longer known.</summary>
    private void DrawBackdrop(Canvas c)
    {
        if (_geometry.Backdrop.Length == 0) return;
        var spread = OnScreen(_relief.BeyondFrame);
        var rings = _geometry.Backdrop.Select(p => Project(p.Ring)).ToArray();
        for (int i = 0; i < rings.Length; i++) c.FillTriangles(rings[i], _geometry.Backdrop[i].Triangles, _relief.Beyond, spread, Color.White);
        foreach (var ring in rings) c.Polyline(ring, Look.MapInk.WithAlpha(0.35f), 1, closed: true);
        var known = OnScreen(_relief.Known);
        float reach = Math.Min(known.Width, known.Height) * 0.09f;
        c.Frame(known, reach, Look.DeepSea);
    }

    private void DrawLand(Canvas c)
    {
        var spread = OnScreen(_relief.Theater);
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            c.FillTriangles(_rings[i], _geometry.Regions[i].Triangles, _relief.Land, spread, Color.White);
            foreach (var island in _geometry.Regions[i].Islands) c.FillTriangles(Project(island.Ring), island.Triangles, _relief.Land, spread, Color.White);
        }
    }

    private void DrawRivers(Canvas c)
    {
        float width = Math.Clamp(Camera.Zoom * 14, 0.9f, 3);
        foreach (var river in _geometry.Rivers) c.Polyline(Project(river), Look.River.WithAlpha(0.75f), width);
    }

    /// <summary>
    /// Lays a light wash and a band along the borders over the land, in the colour of whoever holds
    /// it or in the colours of the chosen layer.
    /// </summary>
    private void DrawHolders(Canvas c)
    {
        var spread = OnScreen(_realms.Frame);
        float near = Math.Clamp((Camera.Closeness - 1) / 1.5f, 0, 1);
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            var color = Tint(_w.Regions[i]).Wash;
            c.FillTriangles(_rings[i], _geometry.Regions[i].Triangles, color);
            foreach (var island in _geometry.Regions[i].Islands) c.FillTriangles(Project(island.Ring), island.Triangles, color);
        }
        // The wide band gives way to the narrow one as the map comes closer, so that the land stays in view.
        foreach (var (bands, share) in ((Picture, float)[])[(_realms.Bands, 1 - near), (_realms.CloseBands, near)])
        {
            if (share == 0) continue;
            for (int i = 0; i < _geometry.Regions.Length; i++)
            {
                var color = Tint(_w.Regions[i]).Band.Fade(share);
                if (color.A == 0) continue;
                c.FillTriangles(_rings[i], _geometry.Regions[i].Triangles, bands, spread, color);
                foreach (var island in _geometry.Regions[i].Islands) c.FillTriangles(Project(island.Ring), island.Triangles, bands, spread, color);
            }
        }
    }

    private (Color Wash, Color Band) Tint(Region r)
    {
        var holder = _countries[r.Controller];
        switch (Layer)
        {
            case MapLayer.Terrain:
                return (holder.WithAlpha(0), holder.WithAlpha(0.5f));
            case MapLayer.Supply:
                if (!_w.Friendly(Perspective, r.Controller)) return (Look.NotOurs.WithAlpha(0.72f), default);
                return (SupplyReach(_w.Countries[Perspective].SupplyReach[r.Index]).WithAlpha(0.66f), default);
            case MapLayer.Relations:
                // The country it is about keeps the colours of its land, and gets a pale outline.
                return r.Controller == Perspective ? default : (RelationColor(r.Controller).WithAlpha(0.42f), RelationColor(r.Controller).WithAlpha(0.8f));
            case MapLayer.Intelligence:
                // Land without recent news sinks into grey.
                if (!_w.Hostile(Perspective, r.Controller)) return (holder.WithAlpha(0.16f), holder.WithAlpha(0.5f));
                float age = Math.Min(1, Age(r.Index) / 240f);
                return (holder.Mix(Look.NotOurs, age).WithAlpha(0.22f + 0.45f * age), holder.WithAlpha(0.8f - 0.5f * age));
            default:
                return (holder.WithAlpha(r.Owner == r.Controller ? 0.10f : 0.36f), holder.WithAlpha(0.72f));
        }
    }

    private static Color SupplyReach(int reach) => reach == 0 ? Look.OutOfReach : Look.BarelyReached.Mix(Look.WellReached, reach / 10_000f);

    /// <summary>Allies in green, others from calm to crisis, and enemies in red.</summary>
    private Color RelationColor(int country)
    {
        if (_w.Hostile(Perspective, country)) return Look.Foe;
        return _w.Friendly(Perspective, country) ? Look.Ally : Strained(_w.Tension(Perspective, country));
    }

    private static Color Strained(int tension) => tension < 3500 ? Look.Calm.Mix(Look.Tense, tension / 3500f) : Look.Tense.Mix(Look.Crisis, Math.Min(1, (tension - 3500) / 3500f));

    /// <summary>What the colours of the chosen layer mean, or nothing if they need no explaining.</summary>
    public (string Label, Color Color)[] Legend => Layer switch
    {
        MapLayer.Relations => [($"{_w.Countries[Perspective].Name}, outlined", Look.Self), ("Ally", Look.Ally), ("Calm", Look.Calm), ("Tense", Look.Tense), ("Crisis", Look.Crisis), ("At war", Look.Foe)],
        MapLayer.Supply => [("Well supplied", Look.WellReached), ("Barely", Look.BarelyReached), ("Out of reach", Look.OutOfReach), ("Not on its side", Look.NotOurs)],
        MapLayer.Terrain => [.. Enum.GetValues<Terrain>().Select(t => (t.ToString(), Look.Ground(t).Low.Mix(Look.Ground(t).High, 0.4f)))],
        _ => [],
    };

    /// <summary>Trees, houses and peaks, once close enough for them to be more than specks.</summary>
    private void DrawTerrainMarks(Canvas c)
    {
        float strength = Layer == MapLayer.Terrain ? 1 : Math.Clamp((Nearness - 1.4f) / 1.5f, 0, 0.75f);
        if (strength == 0) return;
        float unit = Math.Clamp(Camera.Zoom * 24, 1.7f, 9);
        var view = new Rect(0, 0, c.Size.X, c.Size.Y).Inset(-10);
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            var terrain = _w.Regions[i].Def.Terrain;
            var (low, high) = Look.Ground(terrain);
            foreach (var (world, turn) in _geometry.Regions[i].TerrainMarks)
            {
                var p = Camera.ToScreen(world);
                if (!view.Contains(p)) continue;
                float s = unit * (0.75f + 0.5f * turn);
                var dark = Look.MapInk.WithAlpha(0.30f * strength);
                switch (terrain)
                {
                    case Terrain.Forest:
                        c.FillEllipse(p + new Vector2(s * 0.22f, s * 0.3f), s * 0.62f, s * 0.62f, dark);
                        c.FillEllipse(p, s * 0.58f, s * 0.58f, low.Mix(Color.Black, 0.12f).WithAlpha(0.85f * strength));
                        c.FillEllipse(p - new Vector2(s * 0.14f, s * 0.16f), s * 0.32f, s * 0.32f, high.WithAlpha(0.7f * strength));
                        break;
                    case Terrain.Hills:
                        c.Polyline([p + new Vector2(-s, s * 0.35f), p + new Vector2(-s * 0.45f, -s * 0.2f), p + new Vector2(s * 0.35f, -s * 0.2f), p + new Vector2(s, s * 0.35f)], dark, 1.2f);
                        break;
                    case Terrain.Mountains:
                        c.FillTriangle(p + new Vector2(0, -s), p + new Vector2(0, s * 0.7f), p + new Vector2(-s, s * 0.7f), Look.Snow.WithAlpha(0.75f * strength));
                        c.FillTriangle(p + new Vector2(0, -s), p + new Vector2(s, s * 0.7f), p + new Vector2(0, s * 0.7f), Look.MapInk.WithAlpha(0.45f * strength));
                        break;
                    case Terrain.Marsh:
                        c.Line(p + new Vector2(-s, 0), p + new Vector2(s, 0), Look.River.WithAlpha(0.8f * strength), 1.2f);
                        c.Line(p + new Vector2(-s * 0.5f, s * 0.5f), p + new Vector2(s * 0.5f, s * 0.5f), Look.River.WithAlpha(0.8f * strength), 1.2f);
                        break;
                    case Terrain.Urban:
                        float half = s * (0.3f + turn * 0.25f);
                        c.FillRect(new Rect(p.X - half + 1, p.Y - half + 1, half * 2, half * 1.7f), dark);
                        c.FillRect(new Rect(p.X - half, p.Y - half, half * 2, half * 1.7f), high.Mix(Color.White, 0.4f).WithAlpha(0.9f * strength));
                        break;
                }
            }
        }
    }

    private void DrawBorders(Canvas c)
    {
        foreach (var region in _geometry.Regions) foreach (var island in region.Islands) c.Polyline(Project(island.Ring), Look.MapInk.WithAlpha(0.45f), 1, closed: true);
        var fronts = new List<(Vector2[] Line, bool Fighting)>();
        var fights = _w.Battles.Select(b => b.Region).ToHashSet();
        foreach (var b in _geometry.Borders)
        {
            var line = Project(b.Points);
            DrawOwner(c, b, line, b.A, b.B, 1);
            if (b.B >= 0) DrawOwner(c, b, line, b.B, b.A, -1);
            if (b.B < 0)
            {
                c.Polyline(line, Look.MapInk.WithAlpha(0.5f), 1.1f);
                continue;
            }
            Region first = _w.Regions[b.A], second = _w.Regions[b.B];
            if (b.River) c.Polyline(line, Look.River, Math.Clamp(Camera.Zoom * 24, 1.6f, 5));
            if (_w.Hostile(first.Controller, second.Controller)) fronts.Add((Eased(line), fights.Contains(b.A) || fights.Contains(b.B)));
            else if (first.Controller != second.Controller) c.Polyline(line, Look.MapInk.WithAlpha(0.75f), 1.5f);
            else if (first.Owner != second.Owner) c.DashedPath(line, Look.MapInk.WithAlpha(0.6f), 1.2f, 5, 4); // The border as it was before the land was taken.
            else if (!b.River) c.Polyline(line, Look.MapInk.WithAlpha(Math.Clamp(0.10f + 0.06f * Nearness, 0.16f, 0.30f)), 0.9f);
        }
        // Where enemies face each other, above all other borders, and glowing where they fight.
        float width = Math.Clamp(1.8f + Nearness * 0.35f, 2.2f, 3), glow = 0.26f + 0.08f * MathF.Sin(_time * 3);
        foreach (var (line, fighting) in fronts)
        {
            if (!fighting) continue;
            c.Polyline(line, Look.Clash.WithAlpha(glow), width * 6);
            c.Polyline(line, Look.Clash.WithAlpha(glow), width * 3.4f);
        }
        foreach (var (line, _) in fronts) c.Polyline(line, Look.MapInk.WithAlpha(0.72f), width + 2.8f);
        foreach (var (line, _) in fronts) c.Polyline(line, Look.Front, width);
        if (Layer == MapLayer.Relations) Outline(c, Perspective, Look.Self);
    }

    /// <summary>On occupied land, a thin line in the colour of the country it belongs to, just inside its edge.</summary>
    private void DrawOwner(Canvas c, Border b, Vector2[] line, int inside, int outside, int side)
    {
        var r = _w.Regions[inside];
        if (Layer is MapLayer.Relations or MapLayer.Supply || r.Owner == r.Controller || line.Length < 2) return;
        if (outside >= 0 && _w.Regions[outside] is var o && (o.Owner, o.Controller) == (r.Owner, r.Controller)) return;
        float away = side * Math.Clamp(Room * 0.09f, 2.6f, 6);
        var inner = new Vector2[line.Length];
        for (int i = 0; i < line.Length; i++) inner[i] = line[i] + b.Normals[i] * away;
        // Shortened by as much as it is moved, so that pieces do not cross at corners.
        inner = Trimmed(inner, away);
        if (inner.Length > 1) c.Polyline(inner, _countries[r.Owner], Math.Clamp(Room * 0.03f, 1.3f, 2.4f));
    }

    /// <summary>A line without its first and last stretch.</summary>
    private static Vector2[] Trimmed(Vector2[] line, float by)
    {
        by = Math.Abs(by);
        var kept = line.ToList();
        for (int end = 0; end < 2; end++)
        {
            float left = by;
            while (kept.Count > 1)
            {
                float piece = Vector2.Distance(kept[0], kept[1]);
                if (piece > left)
                {
                    kept[0] = Vector2.Lerp(kept[0], kept[1], left / piece);
                    break;
                }
                left -= piece;
                kept.RemoveAt(0);
            }
            kept.Reverse();
        }
        return [.. kept];
    }

    /// <summary>Draws around all the land a country holds.</summary>
    private void Outline(Canvas c, int country, Color color)
    {
        bool Holds(int region) => region >= 0 && _w.Regions[region].Controller == country;
        var lines = _geometry.Borders.Where(b => Holds(b.A) != Holds(b.B)).Select(b => Project(b.Points)).ToList();
        foreach (var line in lines) c.Polyline(line, Look.MapInk.WithAlpha(0.45f), 5.5f);
        foreach (var line in lines) c.Polyline(line, color, 2.6f);
    }

    /// <summary>The same line with its corners cut, so that a front bends instead of zigzagging.</summary>
    private static Vector2[] Eased(Vector2[] line)
    {
        var eased = new List<Vector2> { line[0] };
        for (int i = 1; i < line.Length; i++)
        {
            eased.Add(Vector2.Lerp(line[i - 1], line[i], 0.25f));
            eased.Add(Vector2.Lerp(line[i - 1], line[i], 0.75f));
        }
        eased.Add(line[^1]);
        return [.. eased];
    }

    /// <summary>Each country's name written across its land, while the map is seen from afar.</summary>
    private void DrawCountryNames(Canvas c)
    {
        foreach (var (_, at, country, size, fade) in _countryNames)
        {
            var tone = (Layer is MapLayer.Control or MapLayer.Terrain ? _countries[country].Mix(Look.MapInk, 0.76f) : Look.MapInk).WithAlpha(fade);
            c.HaloText(_strong, _w.Countries[country].Name.ToUpperInvariant(), at + Shift - new Vector2(0, size * 0.65f), size, tone, Look.MapHalo.WithAlpha((Layer is MapLayer.Supply or MapLayer.Relations ? 0.6f : 0.22f) * fade), Align.Center, size * Tracking, 1.6f);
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
                CounterArt.Condition(condition).Mix(Look.MapInk, 0.25f).WithAlpha(0.75f), width);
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
            c.Polyline(ring, Look.MapHalo, 7, closed: true);
            c.Polyline(ring, _countries[Contrast.ControllersThere[region]], 4, closed: true);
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
        // The relations map already outlines the country it is about.
        if (s.Kind == SelectionKind.Country && (Layer != MapLayer.Relations || s.Index != Perspective)) Outline(c, s.Index, Look.Chosen);
        foreach (int region in regions)
        {
            c.Polyline(_rings[region], Look.MapInk.WithAlpha(0.35f), 8, closed: true);
            c.Polyline(_rings[region], Look.Chosen, 3.2f, closed: true);
        }
    }

    // ---- Arrangement ------------------------------------------------------------------------

    private const float Tracking = 0.24f;

    private static bool Overlap(Rect a, Rect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    /// <summary>Finds room for everything again, as if something had changed. For tests.</summary>
    internal List<Marker> Rearranged()
    {
        _arranged = Never;
        Arrange();
        return _markers;
    }

    /// <summary>
    /// Finds room for everything that is written or stands on the map, the least movable first:
    /// places, reports, countries, and then the armies and fights around them.
    /// </summary>
    /// <remarks>
    /// Only what the map shows decides this, never what is selected: marks that moved when clicked
    /// would be missed by the next click.
    /// </remarks>
    private void Arrange()
    {
        // The world can also be changed by hand while the clock stands still, which is an event too.
        var now = (_w.Tick, Camera.Zoom, Layer, Perspective, _w.Events.All.Count, (object?)_realms.Names);
        if (now == _arranged) return;
        // Hours can pass faster than anyone could follow, and counters glide between their places anyway.
        bool sameView = (now.Zoom, now.Layer, now.Perspective) == (_arranged.Zoom, _arranged.Layer, _arranged.Perspective);
        if (sameView && _sinceArranged < 0.12f) return;
        (_arranged, _sinceArranged) = (now, 0);
        PlaceNames();
        PlaceReports();
        _markers = GatherMarkers();
        PlaceCountryNames();
        var depots = _bareDepots.Select(d => new Rect(d.At.X, d.At.Y, 0, 0).Inset(-d.Size * 0.28f - 3));
        _crowd.Settle(_markers, [.. _names.Select(n => n.Room), .. _reports.Select(r => r.Room), .. _countryNames.Select(n => n.Room), .. depots], MayStand);
        // Where there was no room, a name that would be half hidden is better left out until the map is closer.
        for (int i = _names.Count - 1; i >= 0; i--)
        {
            var n = _names[i];
            if (!Covered(n.Room, 0.18f)) continue;
            _names.RemoveAt(i);
            if (Beside(n.Room, r => Taken(r) || Covered(r, 0.05f)) is { } step) _names.Add((n.Room.Moved(step), n.At + step, n.Region, n.Size));
            else if (n.Region.Def.Capital) _names.Add(n);
        }
        for (int i = 0; i < _reports.Count; i++)
        {
            var r = _reports[i];
            if (!Covered(r.Room, 0.12f)) continue;
            _reports.RemoveAt(i--);
            if (Beside(r.Room, x => Taken(x) || Covered(x, 0.05f), Room * 0.6f) is { } step) _reports.Insert(++i, (r.Room.Moved(step), r.At + step, r.Text, r.Region, r.Size));
        }
        _bareDepots.RemoveAll(d => Taken(new Rect(d.At.X, d.At.Y, 0, 0).Inset(-d.Size * 0.28f - 2)) || _markers.Exists(m => Vector2.Distance(m.At, d.At) < m.Radius));
        _standing.Clear();
        foreach (var m in _markers) if (m.Country >= 0) foreach (int f in m.Members) _standing[f] = m;
    }

    /// <summary>
    /// An army may be drawn beside its place, but never on land its enemies hold, unless it is surrounded
    /// in a place too small to show it at all.
    /// </summary>
    private bool MayStand(Marker m, Vector2 at) => m.Country < 0 || MayStand(m.Country, at) || m.Members.TrueForAll(Cramped);

    /// <summary>Whether an army holds an island in enemy land that is too small on the screen for its shields.</summary>
    private bool Cramped(int formation)
    {
        var f = _w.Formations[formation];
        return Span(_geometry.Regions[f.Location].Ring) * Camera.Zoom < CounterSize * 2.5f
            && !_geometry.Borders.Any(b => b.B >= 0 && (b.A == f.Location || b.B == f.Location) && !_w.Hostile(f.Country, _w.Regions[b.A == f.Location ? b.B : b.A].Controller));
    }

    private bool MayStand(int country, Vector2 at)
    {
        int region = _realms.RegionAt(at / Camera.Zoom);
        return region < 0 || !_w.Hostile(country, _w.Regions[region].Controller);
    }

    private bool Taken(Rect room) => _names.Exists(n => Overlap(n.Room, room)) || _reports.Exists(r => Overlap(r.Room, room));

    /// <summary>The shortest step that takes something written to a free place, or null if there is none close by.</summary>
    private static Vector2? Beside(Rect room, Predicate<Rect> taken, float most = float.MaxValue)
    {
        float up = room.Height * 0.6f, across = room.Width * 0.3f;
        foreach (var step in (ReadOnlySpan<Vector2>)[default, new(0, -up), new(0, up), new(-across, 0), new(across, 0), new(0, -up * 2), new(-across, -up), new(across, -up), new(-across, up), new(across, up), new(-across * 2, 0), new(across * 2, 0)])
        {
            if (step.Length() <= most && !taken(room.Moved(step))) return step;
        }
        return null;
    }

    private bool Covered(Rect room, float share)
    {
        float hidden = 0;
        foreach (var m in _markers)
        {
            var both = room.Intersect(new Rect(m.At.X, m.At.Y, 0, 0).Inset(-m.Radius * 0.85f));
            hidden += both.Width * both.Height;
        }
        return hidden > share * room.Width * room.Height;
    }

    /// <summary>Decides which regions are named, and where.</summary>
    private float NameSize => Math.Clamp(Room * 0.155f, 12, 19);

    /// <summary>Above the middle of a region, where its armies are not.</summary>
    private Vector2 NamePlace(int region) => _geometry.Regions[region].Center * Camera.Zoom - new Vector2(0, Math.Clamp(Room * 0.22f, 8, 46));

    private void PlaceNames()
    {
        float size = NameSize;
        // On the intelligence map, what is believed to be somewhere comes before what it is called.
        bool capitals = Room < 45, towns = Room < 68, estimates = Layer == MapLayer.Intelligence && Nearness < 3;
        _names.Clear();
        _bareDepots.Clear();
        // Where names would overlap, the more important place keeps its name and the other shows it closer up.
        foreach (var r in _w.Regions.OrderByDescending(r => r.Def.Capital).ThenByDescending(r => r.Def.DepotCapacity > 0).ThenByDescending(r => r.Def.Population).ThenBy(r => r.Index))
        {
            if (!r.Def.Capital && (capitals || towns && r.Def.DepotCapacity == 0 || estimates && _w.Hostile(Perspective, r.Controller))) continue;
            float height = r.Def.Capital ? size * 1.1f : size;
            var at = NamePlace(r.Index);
            float half = (r.Def.Capital ? _strong : _text).Measure(r.Name, height) / 2;
            float mark = r.Def.DepotCapacity > 0 ? height * 0.56f + 8 : 3;
            var room = new Rect(at.X - half - mark, at.Y - height * 0.7f, half * 2 + mark + 3, height * 1.4f);
            if (Beside(room, x => _names.Exists(n => Overlap(n.Room, x)), Room * 0.25f) is { } step) _names.Add((room.Moved(step), at + step, r, height));
            else if (r.Def.DepotCapacity > 0) _bareDepots.Add((at, r, height));
        }
    }

    /// <summary>
    /// Chooses the place inside each country where its name is large and covers least. A name stays
    /// where it is unless another place is clearly better.
    /// </summary>
    private void PlaceCountryNames()
    {
        _countryNames.Clear();
        float fade = Math.Clamp((5 - Nearness) / 1.5f, 0, 1);
        if (fade == 0 || Layer == MapLayer.Intelligence) return;
        for (int country = 0; country < _realms.Names.Length; country++)
        {
            string name = _w.Countries[country].Name.ToUpperInvariant();
            (Rect Room, Vector2 At, float Size) best = default;
            float score = 0;
            Vector2 chosen = default;
            foreach (var (place, fits) in _realms.Names[country])
            {
                float widest = MathF.Round(Math.Min(fits * Camera.Zoom, 14 + 5 * Nearness));
                if (widest < 8) break;
                // A smaller name in the clear is better than a large one that armies have to avoid.
                foreach (float size in (float[])[Math.Max(widest, 12), Math.Max(MathF.Round(widest * 0.72f), 12)])
                {
                    float width = _strong.Measure(name, size, size * Tracking) + 6;
                    var at = place * Camera.Zoom;
                    var room = new Rect(at.X - width / 2, at.Y - size * 0.6f, width, size * 1.2f);
                    if (_names.Exists(n => Overlap(n.Room, room))) continue;
                    int covered = _markers.Count(m => Overlap(room, new Rect(m.Anchor.X, m.Anchor.Y, 0, 0).Inset(-m.Radius * 1.4f)));
                    float value = size / (1 + covered) * (_namedAt.GetValueOrDefault(country) == place ? 1.15f : 1);
                    if (value <= score) continue;
                    (best, score) = ((room, at, size), value);
                    chosen = place;
                }
            }
            if (score == 0) continue;
            _namedAt[country] = chosen;
            _countryNames.Add((best.Room, best.At, country, best.Size, fade));
        }
    }

    /// <summary>What the chosen country believes about its enemies, in divisions.</summary>
    private void PlaceReports()
    {
        _reports.Clear();
        if (Layer != MapLayer.Intelligence) return;
        var country = _w.Countries[Perspective];
        float size = Math.Clamp(Camera.Zoom * 95, 12, 22);
        // Where reports would overlap, the stronger force is shown, and the other closer up.
        foreach (int r in Enumerable.Range(0, _w.Regions.Length).Where(r => _w.Hostile(Perspective, _w.Regions[r].Controller)).OrderByDescending(r => country.EnemyEstimate[r]))
        {
            float divisions = (float)country.EnemyEstimate[r] / _averagePower;
            string report = divisions < 0.05f ? "none seen" : $"≈ {divisions:F1} div";
            var at = _geometry.Regions[r].Center * Camera.Zoom;
            bool old = Age(r) >= 24;
            float width = Math.Max(_strong.Measure(report, size), old ? _text.Measure(Old(r), AgeSize(size)) : 0) + 6;
            var room = new Rect(at.X - width / 2, at.Y, width, old ? size * 1.2f + AgeSize(size) * 1.3f : size * 1.3f);
            if (Beside(room, Taken, Room * 0.6f) is { } step) _reports.Add((room.Moved(step), at + step, report, r, size));
        }
    }

    private string Old(int region) => Age(region) / 24 is var days && days == 1 ? "1 day old" : $"{days} days old";

    private static float AgeSize(float size) => Math.Max(11, size * 0.75f);

    /// <summary>How wide a counter is on the screen.</summary>
    private float CounterSize => Math.Clamp(Room * 0.34f, 27, 40);

    /// <summary>
    /// The armies and fights to show. From afar, those of one country in neighbouring regions share
    /// a mark, so that the land and the front stay readable. Closer up they come apart again.
    /// </summary>
    private List<Marker> GatherMarkers()
    {
        float size = CounterSize;
        // With the bar below, and the name below that.
        float radius = (Room > 100 ? size * 0.58f : size * 0.5f + 1) + (Labelled ? 7 : 0);
        var armies = new List<Marker>();
        foreach (var group in _w.Formations.Where(f => !f.Destroyed && Visible(f)).GroupBy(f => (f.Location, f.Country)))
        {
            var units = group.ToList();
            int columns = units.Count <= 1 ? 1 : units.Count <= 4 ? 2 : 3;
            bool apart = columns * size * 1.3f <= Span(_geometry.Regions[group.Key.Location].Ring) * Camera.Zoom;
            var places = units.Select((f, i) =>
            {
                int row = i / columns, inRow = Math.Min(columns, units.Count - row * columns);
                var slot = _geometry.Regions[f.Location].Center * Camera.Zoom + (apart ? new Vector2((i % columns - (inRow - 1) / 2f) * radius * 2, row * radius * 2) : default) + new Vector2(0, size * 0.35f);
                var at = slot;
                if (f.NextRegion >= 0)
                {
                    int length = _w.ConnectionBetween(f.Location, f.NextRegion)!.Def.LengthKm * 1000;
                    at = Vector2.Lerp(slot, _geometry.Regions[f.NextRegion].Center * Camera.Zoom, 0.9f * f.ProgressMeters / length);
                }
                // An army that advances waits at the front until the land is taken.
                var home = _geometry.Regions[f.Location].Center * Camera.Zoom;
                for (int back = 1; back <= 8 && !MayStand(f.Country, at); back++) at = Vector2.Lerp(at, home, back / 8f);
                return at;
            }).ToList();
            if (apart) armies.AddRange(units.Select((f, i) => new Marker { Country = f.Country, Members = [f.Index], Anchor = places[i], Radius = radius }));
            else armies.Add(new Marker { Country = group.Key.Country, Members = [.. units.Select(f => f.Index)], Anchor = places.Aggregate(Vector2.Add) / places.Count, Radius = radius });
        }
        // From three counters away when regions are smaller than a counter, down to not at all.
        float reach = size * Math.Clamp(4.6f - 1.4f * Room / size, 0, 3.4f);
        var fights = _w.Battles
            .Where(b => Layer != MapLayer.Intelligence || b.Attackers.Concat(b.Defenders).Any(i => _w.Friendly(Perspective, _w.Formations[i].Country)))
            .Select(b => new Marker { Country = -1, Members = [b.Id], Anchor = _geometry.Regions[b.Region].Center * Camera.Zoom - new Vector2(0, size * 0.6f), Radius = size * 0.52f });
        return [.. _crowd.Join(armies, reach), .. _crowd.Join(fights, Math.Max(reach * 0.8f, size))];
    }

    // ---- Names of places --------------------------------------------------------------------

    private void DrawNames(Canvas c)
    {
        foreach (var (place, r, size) in _bareDepots) DepotMark(c, place + Shift, r, size);
        foreach (var (_, place, r, size) in _names)
        {
            var at = place + Shift;
            if (!InView(at, 220)) continue;
            var font = r.Def.Capital ? _strong : _text;
            c.HaloText(font, r.Name, new(at.X, at.Y - size * 0.7f), size, Look.MapInk, Look.MapHalo.WithAlpha(0.62f), Align.Center, 0, 1.5f);
            if (r.Def.DepotCapacity == 0) continue;
            // To the left of the name.
            DepotMark(c, new(at.X - font.Measure(r.Name, size) / 2 - size * 0.28f - 5, at.Y), r, size);
        }
    }

    /// <summary>The name of the chosen region, if it is not shown anyway and there is room between the marks.</summary>
    private void DrawChosenName(Canvas c, Selection s)
    {
        if (s.Kind != SelectionKind.Region || _names.Exists(n => n.Region.Index == s.Index)) return;
        string name = _w.Regions[s.Index].Name;
        float size = NameSize, half = _text.Measure(name, size) / 2 + 3;
        var at = NamePlace(s.Index);
        var room = new Rect(at.X - half, at.Y - size * 0.7f, half * 2, size * 1.4f);
        if (Beside(room, x => Taken(x) || Covered(x, 0.05f), Room * 0.4f) is not { } step) return;
        c.HaloText(_text, name, at + step + Shift - new Vector2(0, size * 0.7f), size, Look.MapInk, Look.MapHalo.WithAlpha(0.62f), Align.Center, 0, 1.5f);
    }

    /// <summary>A round mark for a depot, hollow while nobody can use it.</summary>
    private void DepotMark(Canvas c, Vector2 at, Region r, float size)
    {
        float radius = size * 0.28f;
        c.FillEllipse(at, radius + 1.5f, radius + 1.5f, Look.MapHalo);
        c.StrokeEllipse(at, radius, radius, Look.MapInk, 1.4f);
        if (r.Controller == r.Owner) c.FillEllipse(at, radius * 0.55f, radius * 0.55f, Look.MapInk);
    }

    private Vector2 LabelAnchor(int region) => Camera.ToScreen(_geometry.Regions[region].Center) - new Vector2(0, Math.Clamp(Room * 0.22f, 8, 46));

    // ---- Air power and nuclear weapons ------------------------------------------------------

    private void DrawBases(Canvas c, Selection s)
    {
        if (_w.Wings.IsEmpty || Room < 68) return;
        float size = Math.Clamp(Camera.Zoom * 34, 6.5f, 10);
        foreach (var group in _w.Wings.Where(a => !a.Destroyed && (Layer != MapLayer.Intelligence || !_w.Hostile(Perspective, a.Country))).GroupBy(a => a.Base))
        {
            // A row of aircraft above the name, one for each wing.
            var wings = group.ToList();
            var at = LabelAnchor(group.Key) - new Vector2((wings.Count - 1) * size * 1.2f, size * 2.1f);
            foreach (var a in wings)
            {
                bool chosen = s.Is(SelectionKind.Wing, a.Index) || s.Is(SelectionKind.Country, a.Country);
                if (InView(at, 20)) CounterArt.PlaneOnMap(c, at, size, chosen ? Look.Chosen : _countries[a.Country]);
                at.X += size * 2.4f;
            }
        }
    }

    private void DrawMission(Canvas c, Selection s)
    {
        if (s.Kind != SelectionKind.Wing || _w.Wings[s.Index] is not { Target: >= 0, Destroyed: false } a) return;
        c.DashedLine(Camera.ToScreen(_geometry.Regions[a.Base].Center), Camera.ToScreen(_geometry.Regions[a.Target].Center), Look.Chosen, 2.4f, 5, 5);
    }

    private void DrawDevastation(Canvas c)
    {
        for (int i = 0; i < _geometry.Regions.Length; i++)
        {
            int hurt = _w.Regions[i].Devastation;
            if (hurt == 0) continue;
            var shape = _geometry.Regions[i];
            c.FillTriangles(_rings[i], shape.Triangles, Look.Scorched.WithAlpha(0.30f + 0.5f * hurt / 10_000f));
            float size = Math.Clamp(Camera.Zoom * 22, 1.2f, 6);
            // Fainter from afar, where the marks run together.
            var ember = Look.Ember.WithAlpha(0.12f + 0.33f * Math.Min(1, size / 6));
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
            foreach (int region in events[i].Regions) c.StrokeEllipse(Camera.ToScreen(_geometry.Regions[region].Center), radius, radius, Look.Flash.WithAlpha(1 - age), 4);
        }
    }

    // ---- Forces -----------------------------------------------------------------------------

    private bool Visible(Formation f) =>
        Layer != MapLayer.Intelligence || !_w.Hostile(Perspective, f.Country);

    private bool Labelled => Room > 135;

    private bool Chosen(Selection s, Formation f) => s.Is(SelectionKind.Formation, f.Index) || f.Command >= 0 && s.Is(SelectionKind.Headquarters, f.Command);

    private void DrawRoutes(Canvas c, Selection selection)
    {
        if (selection.Kind is not (SelectionKind.Formation or SelectionKind.Headquarters)) return;
        foreach (var f in _w.Formations)
        {
            if (Chosen(selection, f) && f.Order.Kind != OrderKind.Hold && _standing.TryGetValue(f.Index, out var mark)) DrawRoute(c, f, mark.At + Shift);
        }
    }

    private void DrawCounters(Canvas c, Selection selection, float ease)
    {
        _counters.Clear();
        float size = CounterSize;
        foreach (var marker in _markers)
        {
            if (marker.Country < 0) continue;
            // Ease in map space, so counters glide between hours but never lag a moving camera.
            var goal = marker.At / Camera.Zoom;
            var middle = Vector2.Zero;
            foreach (int f in marker.Members)
            {
                _shown[f] = float.IsNaN(_shown[f].X) ? goal : Vector2.Lerp(_shown[f], goal, ease);
                middle += _shown[f] / marker.Members.Count;
            }
            var at = Camera.ToScreen(middle);
            if (!InView(at, 60)) continue;
            var units = marker.Members.ConvertAll(f => _w.Formations[f]);
            CounterArt.Draw(c, new Rect(at.X - size / 2, at.Y - size / 2, size, size), units, _countries[marker.Country], units.Exists(f => Chosen(selection, f)), _strong, full: Room > 100);
            _counters.Add((CounterArt.Area(at, size, units.Count > 1), marker.Members));
        }
        if (Labelled) DrawUnitNames(c);
    }

    /// <summary>Below the counters, except where they would cover something.</summary>
    private void DrawUnitNames(Canvas c)
    {
        List<Rect> taken = [.. _counters.Select(x => x.Area), .. _names.Select(n => n.Room.Moved(Shift).Inset(2))];
        for (int i = 0; i < _counters.Count; i++)
        {
            var (area, members) = _counters[i];
            if (members.Count > 1) continue;
            string name = _w.Formations[members[0]].Def.ShortName;
            float width = _strong.Measure(name, 12);
            var room = new Rect(area.Center.X - width / 2, area.Bottom + 1, width, 13);
            if (taken.Exists(t => Overlap(t, room))) continue;
            taken.Add(room);
            c.HaloText(_strong, name, new(area.Center.X, area.Bottom), 12, Look.MapInk, Look.MapHalo.WithAlpha(0.6f), Align.Center);
            float wide = Math.Max(area.Width, width);
            _counters[i] = (new Rect(area.Center.X - wide / 2, area.Y, wide, area.Height + 13), members);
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
            c.DashedLine(previous, to, Look.Chosen, 2.4f, 8, 6);
            previous = to;
            at = next;
        }
    }

    /// <summary>One arrow from each group of armies to the fight, or to the region, that it attacks.</summary>
    private void DrawAttacks(Canvas c)
    {
        var fights = new Dictionary<int, Marker>();
        foreach (var m in _markers) if (m.Country < 0) foreach (var b in _w.Battles) if (m.Members.Contains(b.Id)) fights[b.Region] = m;
        var arrows = _w.Formations
            .Where(f => !f.Destroyed && f.Order.Kind == OrderKind.Attack && Visible(f) && _standing.ContainsKey(f.Index))
            .GroupBy(f => (From: _standing[f.Index], To: fights.GetValueOrDefault(f.Order.Target), Region: fights.ContainsKey(f.Order.Target) ? -1 : f.Order.Target));
        foreach (var g in arrows)
        {
            var from = g.Key.From.At + Shift;
            var to = g.Key.To is { } fight ? fight.At + Shift : Camera.ToScreen(_geometry.Regions[g.Key.Region].Center);
            float far = Vector2.Distance(from, to), start = g.Key.From.Radius * 0.9f, end = g.Key.To?.Radius ?? 4;
            // Too short to be told from the shield and the fight at its ends.
            if (far - start - end < 24 || !InView(from, 200) && !InView(to, 200)) continue;
            float width = Math.Clamp(3.5f + g.Count() * 1.5f, 5, 10) * Math.Clamp(Room / 80, 0.8f, 1.6f);
            Arrow(c, from, to, start / far, 1 - (end + 2) / far, width + 2.2f, Look.MapHalo);
            Arrow(c, from, to, start / far, 1 - (end + 2) / far, width, _countries[g.Key.From.Country]);
        }
    }

    /// <summary>A bent arrow that grows out of nothing and is solid at its head, with soft edges.</summary>
    private static void Arrow(Canvas c, Vector2 from, Vector2 to, float start, float end, float width, Color color)
    {
        const int steps = 10, across = 4;
        var bend = new Vector2(from.Y - to.Y, to.X - from.X) * 0.14f;
        Vector2 On(float t) => Vector2.Lerp(Vector2.Lerp(from, (from + to) / 2 + bend, t), Vector2.Lerp((from + to) / 2 + bend, to, t), t);
        Vector2 Across(float t)
        {
            var along = Vector2.Normalize(On(t + 0.02f) - On(t - 0.02f));
            return new Vector2(-along.Y, along.X);
        }
        float head = Math.Min(0.5f * (end - start), width * 1.4f / Math.Max(1, Vector2.Distance(from, to)));
        Span<Vector2> points = stackalloc Vector2[(steps + 1) * across];
        Span<Color> colors = stackalloc Color[points.Length];
        Span<int> triangles = stackalloc int[steps * (across - 1) * 6];
        int next = 0;
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps, at = start + (end - head - start) * t, half = width * (0.14f + 0.30f * t);
            var side = Across(at);
            var tone = color.Fade(Math.Min(1, t * 1.8f));
            for (int k = 0; k < across; k++)
            {
                points[i * across + k] = On(at) + side * (k switch { 0 => half + 0.5f, 1 => Math.Max(0, half - 0.5f), 2 => -Math.Max(0, half - 0.5f), _ => -half - 0.5f });
                colors[i * across + k] = k is 0 or 3 ? color.Fade(0) : tone;
                if (i == steps || k == across - 1) continue;
                int a = i * across + k;
                foreach (int corner in (ReadOnlySpan<int>)[a, a + 1, a + across + 1, a, a + across + 1, a + across]) triangles[next++] = corner;
            }
        }
        c.FillTriangles(points, triangles, colors);
        var neck = On(end - head);
        var wide = Across(end - head) * width;
        c.FillTriangle(neck + wide, On(end), neck - wide, color);
        c.Polyline([neck + wide, On(end), neck - wide], color.Fade(0.6f), 0.8f, closed: true);
    }

    private void DrawBattles(Canvas c)
    {
        _fights.Clear();
        foreach (var marker in _markers)
        {
            if (marker.Country >= 0) continue;
            var battles = _w.Battles.Where(b => marker.Members.Contains(b.Id)).ToList();
            var at = marker.At + Shift;
            if (battles.Count == 0 || !InView(at, 60)) continue;
            // Seen together, the largest fight decides whose colours are shown.
            var largest = battles.MaxBy(b => b.AttackPower + b.DefensePower)!;
            float share = (float)((double)battles.Sum(b => b.AttackPower) / Math.Max(1, battles.Sum(b => b.AttackPower + b.DefensePower)));
            CounterArt.Fight(c, at, marker.Radius, share, _countries[_w.Formations[largest.Attackers[0]].Country], _countries[_w.Formations[largest.Defenders[0]].Country]);
            CounterArt.Number(c, _strong, new Rect(at.X, at.Y, 0, 0).Inset(-marker.Radius), battles.Count);
            _fights.Add((at, marker.Radius, battles));
        }
    }

    /// <summary>Hours since the chosen country last had news of a hostile region.</summary>
    private long Age(int region) => _w.Countries[Perspective].EstimateTick[region] is var seen and >= 0 ? _w.Tick - seen : 0;

    /// <summary>What is known about the enemy, fading as reports age.</summary>
    private void DrawEstimates(Canvas c)
    {
        foreach (var (_, place, report, region, size) in _reports)
        {
            long days = Age(region) / 24;
            var at = place + Shift;
            if (!InView(at, 120)) continue;
            float fade = 1 - Math.Min(0.22f, days / 25f);
            var halo = Look.MapHalo.WithAlpha(0.55f * fade);
            c.HaloText(_strong, report, at, size, Look.MapInk.WithAlpha(fade), halo, Align.Center);
            if (days > 0) c.HaloText(_text, Old(region), at + new Vector2(0, size * 1.2f), AgeSize(size), Look.MapInk.WithAlpha(fade), halo, Align.Center);
        }
    }
}
