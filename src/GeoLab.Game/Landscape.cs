using GeoLab.Simulation.Model;

namespace GeoLab.Game;

/// <summary>
/// The outlines and the painted land of a map. Painting takes about a second, so it happens in the
/// background, and the last landscape is kept: the menu's preview, the simulation started from it and
/// other scenarios on the same map all share it.
/// </summary>
internal sealed class Landscape
{
    private static readonly Lock Gate = new();
    private static (ulong Key, Task<Landscape> Made)? _last;

    public MapGeometry Geometry { get; }
    public Relief Relief { get; }

    private Landscape(World w)
    {
        Geometry = new MapGeometry(w);
        Relief = new Relief(w, Geometry);
        // Painting leaves hundreds of megabytes behind, which would otherwise stay for a long time.
        GC.Collect(2, GCCollectionMode.Aggressive);
    }

    /// <summary>Reads only what never changes in a world, so the simulation may go on meanwhile.</summary>
    public static Task<Landscape> For(World w)
    {
        ulong key = Fingerprint(w);
        lock (Gate)
        {
            if (_last is { } last && last.Key == key && !last.Made.IsFaulted) return last.Made;
            var made = Task.Run(() => new Landscape(w));
            _last = (key, made);
            return made;
        }
    }

    /// <summary>Covers everything the outlines and the painting depend on.</summary>
    internal static ulong Fingerprint(World w)
    {
        ulong hash = 14695981039346656037;
        void Add(int value) => hash = (hash ^ (uint)value) * 1099511628211;
        void AddAll(int[] values)
        {
            Add(values.Length);
            foreach (int v in values) Add(v);
        }
        foreach (var r in w.Regions)
        {
            Add((int)r.Def.Terrain);
            AddAll(r.Def.Polygon);
            AddAll(r.Def.Center);
            foreach (int[] island in r.Def.Islands) AddAll(island);
        }
        foreach (var c in w.Connections)
        {
            Add(c.A);
            Add(c.B);
            Add(c.Def.River ? 1 : 0);
        }
        foreach (int[] land in w.Scenario.Presentation.Backdrop.Land) AddAll(land);
        foreach (int[] river in w.Scenario.Presentation.Backdrop.Rivers) AddAll(river);
        return hash;
    }
}
