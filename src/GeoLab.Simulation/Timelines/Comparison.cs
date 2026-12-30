using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Timelines;

/// <summary>One country in two timelines at the same hour.</summary>
public sealed record CountryContrast(int Country, int RegionsHere, int RegionsThere, long CasualtiesHere, long CasualtiesThere, int FormationsHere, int FormationsThere);

/// <summary>How two timelines differ at the same hour.</summary>
public sealed class Comparison
{
    private Comparison(Timeline other, long tick, IReadOnlyList<int> controllers, IReadOnlyList<int> regions, IReadOnlyList<CountryContrast> countries, long? split) =>
        (Other, Tick, ControllersThere, DifferentRegions, Countries, FirstDifference) = (other, tick, controllers, regions, countries, split);

    public Timeline Other { get; }
    public long Tick { get; }
    /// <summary>Who holds each region in the other timeline.</summary>
    public IReadOnlyList<int> ControllersThere { get; }
    /// <summary>Regions held by someone else in the other timeline.</summary>
    public IReadOnlyList<int> DifferentRegions { get; }
    public IReadOnlyList<CountryContrast> Countries { get; }
    /// <summary>The hour of the first event found in only one of them, or null if the records agree so far.</summary>
    public long? FirstDifference { get; }

    /// <summary>
    /// Compares the hour being watched with the same hour of another timeline. Returns null if the
    /// other timeline has not been simulated that far.
    /// </summary>
    public static Comparison? With(Experiment experiment, Timeline other)
    {
        long tick = experiment.Tick;
        if (tick > other.End) return null;
        World here = experiment.Simulator.World, there = experiment.Visit(other, tick).World;
        var countries = here.Countries.Select(c => new CountryContrast(c.Index,
            here.Regions.Count(r => r.Controller == c.Index), there.Regions.Count(r => r.Controller == c.Index),
            c.Casualties, there.Countries[c.Index].Casualties,
            here.Formations.Count(f => f.Country == c.Index && !f.Destroyed), there.Formations.Count(f => f.Country == c.Index && !f.Destroyed))).ToList();
        var regions = here.Regions.Where(r => there.Regions[r.Index].Controller != r.Controller).Select(r => r.Index).ToList();
        return new Comparison(other, tick, [.. there.Regions.Select(r => r.Controller)], regions, countries, Split(experiment.Current, other, tick));
    }

    private static long? Split(Timeline a, Timeline b, long tick)
    {
        int shared = 0;
        while (shared < a.Events.Count && shared < b.Events.Count && Same(a.Events[shared], b.Events[shared])) shared++;
        long next = long.MaxValue;
        if (shared < a.Events.Count) next = a.Events[shared].Tick;
        if (shared < b.Events.Count) next = Math.Min(next, b.Events[shared].Tick);
        return next <= tick ? next : null;
    }

    private static bool Same(Events.SimEvent a, Events.SimEvent b) =>
        ReferenceEquals(a, b) || a.Tick == b.Tick && a.Kind == b.Kind && a.Headline == b.Headline && a.Causes.SequenceEqual(b.Causes) && a.Changes.SequenceEqual(b.Changes);
}
