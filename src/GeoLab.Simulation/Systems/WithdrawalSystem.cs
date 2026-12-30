using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>Retreats, encirclement and the loss of whole formations.</summary>
internal static class WithdrawalSystem
{
    /// <summary>The safest neighbouring region to fall back to, or -1 when encircled.</summary>
    public static int FindRefuge(World w, Formation f)
    {
        int best = -1;
        long bestScore = long.MinValue;
        var country = w.Countries[f.Country];
        foreach (var link in w.Regions[f.Location].Links)
        {
            int r = link.Region;
            if (!w.CanEnterFreely(f.Country, r)) continue;
            int hostileNeighbors = w.Regions[r].Links.Count(l => w.Hostile(f.Country, w.Regions[l.Region].Controller));
            long score = country.SupplyReach[r] - hostileNeighbors * 2500L - (w.BattleIn(r) is null ? 0 : 6000);
            if (score > bestScore)
            {
                bestScore = score;
                best = r;
            }
        }
        return best;
    }

    public static int Retreat(World w, Formation f, int refuge, List<EventCause> causes, int[] causedBy)
    {
        int moraleBefore = f.Morale;
        f.Morale = Fx.Clamp(f.Morale - 700);
        f.Entrenchment = 0;
        int id = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.FormationRetreated, Importance = 1,
            Headline = $"{f.Name} retreats from {w.Regions[f.Location].Name}",
            Countries = [f.Country], Regions = [f.Location, refuge], Formations = [f.Index],
            Causes = causes,
            Changes =
            [
                new(f.Def.ShortName, "Orders", f.Order.Kind.ToString(), "Withdraw to " + w.Regions[refuge].Name),
                new(f.Def.ShortName, "Morale", Fx.Percent(moraleBefore), Fx.Percent(f.Morale)),
            ],
            CausedBy = causedBy.Where(e => e >= 0).ToArray(),
        });
        Orders.Issue(w, f, OrderKind.Retreat, refuge, $"Withdrawing to {w.Regions[refuge].Name}. {causes[0].Factor}: {causes[0].Detail}", id);
        // The refuge is always next door. Path finding would fail once this region is in enemy hands.
        f.NextRegion = refuge;
        return id;
    }

    /// <summary>Removes the formation from play. Its people and equipment are lost.</summary>
    public static int Destroy(World w, Formation f, string verb, List<EventCause> causes, int[] causedBy)
    {
        var region = w.Regions[f.Location];
        int id = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.FormationDestroyed, Importance = 3,
            Headline = $"{f.Name} {verb} in {region.Name}",
            Countries = [f.Country], Regions = [f.Location], Formations = [f.Index],
            Causes = causes,
            Changes = [new(f.Def.ShortName, "Personnel", Fx.Number(f.Personnel), "0")],
            CausedBy = causedBy.Where(e => e >= 0).ToArray(),
        });
        w.Countries[f.Country].Casualties += f.Personnel;
        f.Personnel = 0;
        f.Equipment.Fill(0);
        f.Damaged.Fill(0);
        f.Fuel = f.Ammo = 0;
        f.Organization = 0;
        f.InBattle = false;
        f.Destroyed = true;
        Orders.Issue(w, f, OrderKind.Hold, -1, "Destroyed.", id);
        return id;
    }

    /// <summary>
    /// Re-routes retreats whose refuge has been taken, and moves out formations left on land that
    /// has passed to a country they may not stand beside, even if the two are not at war.
    /// </summary>
    public static void Step(World w)
    {
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            if (!f.Retreating)
            {
                if (!w.CanEnterFreely(f.Country, f.Location)) Expel(w, f);
                continue;
            }
            if (w.CanEnterFreely(f.Country, f.Order.Target)) continue;
            string lost = w.Regions[f.Order.Target].Name;
            int refuge = FindRefuge(w, f);
            var cause = new EventCause("Route cut", $"{lost} was no longer in friendly hands.", 15_000);
            if (refuge >= 0) Retreat(w, f, refuge, [cause], [f.Order.EventId]);
            else if (!w.CanEnterFreely(f.Country, f.Location)) Destroy(w, f, "is cut off and surrenders", [cause], [f.Order.EventId]);
            else Orders.Issue(w, f, OrderKind.Hold, -1, $"Encircled in {w.Regions[f.Location].Name}. {cause.Detail}", f.Order.EventId);
        }
    }

    private static void Expel(World w, Formation f)
    {
        var region = w.Regions[f.Location];
        string holder = w.Countries[region.Controller].Name;
        var cause = new EventCause("Region changed hands", $"{region.Name} passed to {holder}, which gives this formation no right to stay.", 15_000);
        int refuge = FindRefuge(w, f);
        int[] causedBy = [w.LastControlEvent[f.Location]];
        if (refuge >= 0) Retreat(w, f, refuge, [cause], causedBy);
        else Destroy(w, f, w.Hostile(f.Country, region.Controller) ? "is cut off and surrenders" : "is interned", [cause], causedBy);
    }
}
