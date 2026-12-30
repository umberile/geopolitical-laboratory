using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Consumption and delivery of fuel and ammunition. Supplies leave national depots and follow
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
            var t = f.Template;
            bool moving = f.NextRegion >= 0 && !f.InBattle;
            int fuelPerDay = f.InBattle ? t.FuelCombat : moving ? t.FuelMoving : t.FuelIdle;
            f.Fuel = Math.Max(0, f.Fuel - Fx.Mul(fuelPerDay * 1000L / 24, f.Manning));
            if (f.InBattle) f.Ammo = Math.Max(0, f.Ammo - Fx.Mul(t.AmmoCombat * 1000L / 24, f.Manning));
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

        // Rotate who draws on shared roads first, so no country is always favoured.
        int n = w.Countries.Length;
        int first = (int)(w.Tick / DeliveryInterval % n);
        for (int i = 0; i < n; i++) DeliverFor(w, w.Countries[(first + i) % n], roads);
    }

    /// <summary>Recomputes how far the country's depots reach. Returns the route tree.</summary>
    public static int[] UpdateReach(World w, Country country)
    {
        var depots = w.Regions
            .Where(r => r.Def.DepotCapacity > 0 && r.Owner == country.Index && r.Controller == country.Index)
            .Select(r => r.Index);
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

    private static void DeliverFor(World w, Country country, long[] roads)
    {
        int[] previous = UpdateReach(w, country);
        var depotLeft = new long[w.Regions.Length];
        foreach (var r in w.Regions)
        {
            depotLeft[r.Index] = Fx.Mul(r.Def.DepotCapacity * 1000L / DeliveriesPerDay, r.Infrastructure);
        }

        // The emptiest formations are served first.
        var queue = w.Formations
            .Where(f => !f.Destroyed && f.Country == country.Index)
            .OrderBy(f => Math.Min(f.FuelDays, f.AmmoDays)).ThenBy(f => f.Index);
        foreach (var f in queue)
        {
            // A formation withdrawing from lost ground is served where it is heading.
            int at = w.CanEnterFreely(f.Country, f.Location) || f.NextRegion < 0 ? f.Location : f.NextRegion;
            f.Connected = country.SupplyReach[at] > 0;
            if (f.Connected) DeliverTo(w, country, f, at, previous, roads, depotLeft);
            else
            {
                f.LastDelivery = 0;
                f.SupplyConstraint = "No friendly route led back to a depot.";
            }
            UpdateStatus(w, f);
        }
    }

    private static void DeliverTo(World w, Country country, Formation f, int location, int[] previous, long[] roads, long[] depotLeft)
    {
        long needFuel = f.FuelCapacity - f.Fuel, needAmmo = f.AmmoCapacity - f.Ammo;
        long need = needFuel + needAmmo;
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
        long haul = 2L * (f.Template.FuelCombat + f.Template.AmmoCombat) * 1000 / DeliveriesPerDay;
        Limit(Fx.Mul(haul, reach), $"The supply line was long: reach here was {Fx.Percent(reach)}.");

        int at = location;
        while (previous[at] >= 0)
        {
            var road = w.ConnectionBetween(at, previous[at])!;
            Limit(roads[road.Index], $"The road between {w.Regions[at].Name} and {w.Regions[previous[at]].Name} was at capacity.");
            at = previous[at];
        }
        Limit(depotLeft[at], $"The depot at {w.Regions[at].Name} was issuing all it could.");

        long fuel = Math.Min(limit * needFuel / need, country.Fuel);
        long ammo = Math.Min(limit * needAmmo / need, country.Ammo);
        if (country.Fuel < limit * needFuel / need) constraint = $"{country.Name} had run out of fuel.";
        if (country.Ammo < limit * needAmmo / need) constraint = $"{country.Name} had run out of ammunition.";
        f.Fuel += fuel;
        f.Ammo += ammo;
        country.Fuel -= fuel;
        country.Ammo -= ammo;

        long moved = fuel + ammo;
        for (int r = location; previous[r] >= 0; r = previous[r]) roads[w.ConnectionBetween(r, previous[r])!.Index] -= moved;
        depotLeft[at] -= moved;
        f.LastDelivery = Fx.Ratio(moved, need);
        f.SupplyConstraint = constraint;
    }

    private static void UpdateStatus(World w, Formation f)
    {
        int days = Math.Min(f.FuelDays, f.AmmoDays);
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
                    new EventCause("Stocks on hand", $"Combat supply for {Days(f.FuelDays)} days of fuel and {Days(f.AmmoDays)} of ammunition.", 6000),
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
                        : new EventCause("Stocks rebuilt", $"Combat supply rose to {Days(f.FuelDays)} days of fuel and {Days(f.AmmoDays)} of ammunition.", Fx.One),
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
    private static string Days(int bps) => Fx.Times(bps);
}
