using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Consumption and delivery of whatever the scenario's armies use up. Supplies leave national depots and follow
/// real connections, so tonnage is limited by stocks, depots, the narrowest road on the way, and
/// how far the front has moved from the depot.
/// </summary>
internal static class LogisticsSystem
{
    public const int DeliveryInterval = 6;
    private const int DeliveriesPerDay = 24 / DeliveryInterval;

    public static void Consume(World w)
    {
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            int[] perDay = f.InBattle ? f.Type.Combat : f.NextRegion >= 0 ? f.Type.Moving : f.Type.Idle;
            for (int i = 0; i < perDay.Length; i++) f.Supplies[i] = Math.Max(0, f.Supplies[i] - Fx.Mul(perDay[i] * 1000L / 24, f.Manning));
        }
    }

    public static void Deliver(World w)
    {
        var roads = new long[w.Connections.Length];
        foreach (var c in w.Connections)
        {
            int condition = (w.Regions[c.A].Infrastructure + w.Regions[c.B].Infrastructure) / 2;
            roads[c.Index] = Fx.Mul(c.Def.Capacity * 1000L / DeliveriesPerDay, condition);
        }

        int n = w.Countries.Length;
        int first = (int)(w.Tick / DeliveryInterval % n);
        var depotLeft = new long[w.Regions.Length];
        foreach (var r in w.Depots) depotLeft[r.Index] = Fx.Mul(r.Def.DepotCapacity * 1000L / DeliveriesPerDay, r.Infrastructure);
        var routes = w.Countries.Select(c => UpdateReach(w, c)).ToArray();
        // Everyone waits in one line, because allies share roads and depots. The emptiest formations are
        // served first, and countries take turns at going first among equals.
        foreach (var f in w.Formations.Where(f => !f.Destroyed).OrderBy(f => f.ScarcestDays).ThenBy(f => (f.Country - first + n) % n).ThenBy(f => f.Index))
        {
            var country = w.Countries[f.Country];
            // A formation withdrawing from lost ground is served where it is heading.
            int at = w.CanEnterFreely(f.Country, f.Location) || f.NextRegion < 0 ? f.Location : f.NextRegion;
            f.Connected = country.SupplyReach[at] > 0;
            if (f.Connected) DeliverTo(w, country, f, at, routes[f.Country], roads, depotLeft);
            else
            {
                f.LastDelivery = 0;
                f.SupplyConstraint = "No friendly route led back to a depot.";
            }
            UpdateStatus(w, f);
        }
    }

    /// <summary>True if the region has a depot in its owner's hands that this country may use.</summary>
    internal static bool CanDraw(World w, int country, Region r) =>
        r.Def.DepotCapacity > 0 && r.Controller == r.Owner && r.DepotUsers.Contains(country) && w.Friendly(country, r.Owner);

    /// <summary>Recomputes how far the country's depots reach. Returns the route tree.</summary>
    public static int[] UpdateReach(World w, Country country)
    {
        var depots = w.Depots.Where(r => CanDraw(w, country.Index, r)).Select(r => r.Index);
        var (distance, previous) = PathFinder.Explore(w, depots, (from, link) =>
        {
            if (!w.CanEnterFreely(country.Index, link.Region)) return -1;
            int condition = Math.Max(1000, (w.Regions[from].Infrastructure + w.Regions[link.Region].Infrastructure) / 2);
            return w.Connections[link.Connection].Def.LengthKm * (long)w.Rules.ReachLossPer10Km / 10 * Fx.One / condition;
        });
        for (int r = 0; r < distance.Length; r++)
        {
            // Any connected region receives at least a trickle.
            country.SupplyReach[r] = distance[r] == PathFinder.Unreachable ? 0 : Fx.Clamp(Fx.One - distance[r], 500);
        }
        return previous;
    }

    private static void DeliverTo(World w, Country country, Formation f, int location, int[] previous, long[] roads, long[] depotLeft)
    {
        long need = 0;
        for (int i = 0; i < f.Supplies.Count; i++) need += f.Capacity(i) - f.Supplies[i];
        if (need <= 0)
        {
            f.LastDelivery = Fx.One;
            f.SupplyConstraint = "";
            return;
        }

        long limit = need;
        string constraint = "";
        void Limit(long amount, string why)
        {
            if (amount >= limit) return;
            limit = Math.Max(0, amount);
            constraint = why;
        }

        // Trucks can bring twice a day's combat needs next to a depot, and less the longer the trip.
        int reach = country.SupplyReach[location];
        long haul = 2L * f.Type.CombatTotal * 1000 / DeliveriesPerDay;
        Limit(Fx.Mul(haul, reach), $"The supply line was long: reach here was {Fx.Percent(reach)}.");

        int at = location;
        while (previous[at] >= 0)
        {
            var road = w.ConnectionBetween(at, previous[at])!;
            Limit(roads[road.Index], $"The road between {w.Regions[at].Name} and {w.Regions[previous[at]].Name} was at capacity.");
            at = previous[at];
        }
        Limit(depotLeft[at], $"The depot at {w.Regions[at].Name} was issuing all it could.");

        // Every supply gets its share of the space, and the first one the country has run out of is named.
        long moved = 0;
        int empty = -1;
        for (int i = 0; i < f.Supplies.Count; i++)
        {
            long share = limit * (f.Capacity(i) - f.Supplies[i]) / need, sent = Math.Min(share, country.Supplies[i]);
            if (sent < share && empty < 0) empty = i;
            f.Supplies[i] += sent;
            country.Supplies[i] -= sent;
            moved += sent;
        }
        if (empty >= 0) constraint = $"{country.Name} had run out of {w.Scenario.Supplies[empty].Name.ToLowerInvariant()}.";
        for (int r = location; previous[r] >= 0; r = previous[r]) roads[w.ConnectionBetween(r, previous[r])!.Index] -= moved;
        depotLeft[at] -= moved;
        f.LastDelivery = Fx.Ratio(moved, need);
        f.SupplyConstraint = constraint;
    }

    private static void UpdateStatus(World w, Formation f)
    {
        int days = f.ScarcestDays;
        // Leaving a crisis takes a clear margin, so the status does not flicker around the line.
        int critical = f.Supply == SupplyStatus.Critical ? 10_000 : 7500;
        var status = !f.Connected ? SupplyStatus.CutOff
            : days >= 25_000 ? SupplyStatus.Full
            : days >= 15_000 ? SupplyStatus.Adequate
            : days >= critical ? SupplyStatus.Strained
            : SupplyStatus.Critical;
        var before = f.Supply;
        if (status == before) return;
        f.Supply = status;

        bool wasBad = before >= SupplyStatus.Critical, isBad = status >= SupplyStatus.Critical;
        if (isBad && status > before)
        {
            string constraint = f.SupplyConstraint.Length > 0 ? f.SupplyConstraint : "Consumption outran deliveries.";
            w.Events.Add(new SimEvent
            {
                Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.SupplyWorsened,
                Importance = status == SupplyStatus.CutOff ? 2 : 1,
                Headline = status == SupplyStatus.CutOff
                    ? $"{f.Name} is cut off in {w.Regions[f.Location].Name}"
                    : $"{f.Name} runs critically short of supplies",
                Countries = [f.Country], Regions = [f.Location], Formations = [f.Index],
                Causes =
                [
                    new EventCause(status == SupplyStatus.CutOff ? "Isolated" : "Delivery limited", constraint, Fx.One),
                    new EventCause("Stocks on hand", $"Enough to fight on for: {OnHand(w, f)}.", 6000),
                ],
                Changes = [new(f.Def.ShortName, "Supply", Label(before), Label(status))],
                CausedBy = status == SupplyStatus.CutOff && LastLossAroundPocket(w, f) is var cut and >= 0 ? [cut] : [],
            });
        }
        else if (wasBad && !isBad)
        {
            w.Events.Add(new SimEvent
            {
                Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.SupplyRecovered, Importance = 1,
                Headline = $"{f.Name} is resupplied",
                Countries = [f.Country], Regions = [f.Location], Formations = [f.Index],
                Causes =
                [
                    before == SupplyStatus.CutOff
                        ? new EventCause("Deliveries resumed", $"A route back to a depot was open again. {Fx.Percent(f.LastDelivery)} of the requested tonnage arrived.", Fx.One)
                        : new EventCause("Stocks rebuilt", $"Now enough to fight on for: {OnHand(w, f)}.", Fx.One),
                ],
                Changes = [new(f.Def.ShortName, "Supply", Label(before), Label(status))],
            });
        }
    }

    /// <summary>The latest change of control on the edge of the isolated area, or -1.</summary>
    private static int LastLossAroundPocket(World w, Formation f)
    {
        var (inside, _) = PathFinder.Explore(w, [f.Location], (_, link) => w.CanEnterFreely(f.Country, link.Region) ? 1 : -1);
        int latest = -1;
        foreach (var r in w.Regions)
        {
            if (inside[r.Index] == PathFinder.Unreachable) continue;
            foreach (var link in r.Links)
            {
                if (!w.CanEnterFreely(f.Country, link.Region)) latest = Math.Max(latest, w.LastControlEvent[link.Region]);
            }
        }
        return latest;
    }

    private static string Label(SupplyStatus s) => s == SupplyStatus.CutOff ? "Cut off" : s.ToString();
    /// <summary>For example "1.2 days (ammunition), 3.0 days (fuel)".</summary>
    private static string OnHand(World w, Formation f) => string.Join(", ", w.Scenario.Supplies
        .Select((s, i) => (s.Name, Index: i)).Where(s => f.Uses(s.Index)).Select(s => $"{Fx.Times(f.SupplyDays(s.Index))} days ({s.Name.ToLowerInvariant()})"));
}
