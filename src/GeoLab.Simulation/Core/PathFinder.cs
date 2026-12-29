using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Core;

/// <summary>Shortest paths over the region graph. Ties always resolve to the lowest region index.</summary>
public static class PathFinder
{
    public const long Unreachable = long.MaxValue;

    /// <summary>Cost of using a link, or a negative number if it cannot be used.</summary>
    public delegate long LinkCost(int from, Link link);

    public static (long[] Distance, int[] Previous) Explore(World w, IEnumerable<int> sources, LinkCost cost)
    {
        int n = w.Regions.Length;
        var distance = new long[n];
        var previous = new int[n];
        var done = new bool[n];
        Array.Fill(distance, Unreachable);
        Array.Fill(previous, -1);
        foreach (int s in sources) distance[s] = 0;

        while (true)
        {
            int current = -1;
            for (int i = 0; i < n; i++)
            {
                if (!done[i] && distance[i] != Unreachable && (current < 0 || distance[i] < distance[current])) current = i;
            }
            if (current < 0) return (distance, previous);
            done[current] = true;
            foreach (var link in w.Regions[current].Links)
            {
                if (done[link.Region]) continue;
                long step = cost(current, link);
                if (step < 0) continue;
                long total = distance[current] + step;
                if (total < distance[link.Region])
                {
                    distance[link.Region] = total;
                    previous[link.Region] = current;
                }
            }
        }
    }

    /// <summary>Travel cost over a link in road kilometres, adjusted for terrain and road quality.</summary>
    public static long TravelCost(World w, int from, Link link)
    {
        var to = w.Regions[link.Region];
        long length = w.Connections[link.Connection].Def.LengthKm;
        int roads = 5000 + (w.Regions[from].Infrastructure + to.Infrastructure) / 4;
        return length * 100 * Fx.One / w.Rules.TerrainSpeed[(int)to.Def.Terrain] * Fx.One / roads;
    }

    /// <summary>Distances from every region to the destination through territory the country may enter.</summary>
    public static (long[] Distance, int[] Next) ToDestination(World w, int country, int destination) =>
        Explore(w, [destination], (from, link) =>
            w.CanEnterFreely(country, link.Region) ? TravelCost(w, from, link) : -1);

    /// <summary>First region on the way, or -1 if there is no friendly route.</summary>
    public static int NextHop(World w, int country, int from, int to)
    {
        if (from == to || !w.CanEnterFreely(country, to)) return -1;
        var (distance, next) = ToDestination(w, country, to);
        return distance[from] == Unreachable ? -1 : next[from];
    }
}
