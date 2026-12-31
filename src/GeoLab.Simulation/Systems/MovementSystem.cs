using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>Moves formations along connections and changes control of regions they enter.</summary>
internal static class MovementSystem
{
    public static void Step(World w)
    {
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            switch (f.Order.Kind)
            {
                case OrderKind.Attack: Advance(w, f); break;
                case OrderKind.Move when !f.InBattle: Travel(w, f); break;
                case OrderKind.Retreat: Travel(w, f); break;
            }
        }
    }

    /// <summary>Metres this formation covers in an hour while entering the given region.</summary>
    public static int Speed(World w, Formation f, int into)
    {
        var region = w.Regions[into];
        long speed = f.Template.SpeedKmPerDay * 1000L / 24;
        speed = Fx.Mul(speed, 5000 + (region.Infrastructure + w.Regions[f.Location].Infrastructure) / 4);
        speed = Fx.Mul(speed, w.Rules.TerrainSpeed[(int)region.Def.Terrain]);
        speed = Fx.Mul(speed, Fx.Lerp(10_000, 7000, f.Fatigue));
        if (!w.CanEnterFreely(f.Country, into)) speed = Fx.Mul(speed, w.Rules.HostileTerritorySpeed);
        for (int i = 0; i < f.Supplies.Count; i++)
        {
            if (f.Supplies[i] <= 0 && f.Uses(i)) speed = Fx.Mul(speed, w.Scenario.Supplies[i].SpeedWithout);
        }
        return (int)Math.Max(1, speed);
    }

    private static void Advance(World w, Formation f)
    {
        int target = f.Order.Target;
        if (!w.Hostile(f.Country, w.Regions[target].Controller))
        {
            // An ally or another attacker got there first. Finish the move if already well on the way.
            int length = w.ConnectionBetween(f.Location, target) is { } c ? c.Def.LengthKm * 1000 : 0;
            if (w.CanEnterFreely(f.Country, target) && f.NextRegion == target && f.ProgressMeters * 2L > length)
            {
                f.Order.Kind = OrderKind.Move;
                f.Order.Reason = $"Following up into {w.Regions[target].Name}.";
                Travel(w, f);
            }
            else
            {
                Orders.Issue(w, f, OrderKind.Hold, -1, w.IsAtWar(f.Country) ? $"{w.Regions[target].Name} was already taken. Awaiting new orders." : "The fighting has stopped.", f.Order.EventId);
            }
            return;
        }
        if (w.IsContestedAgainst(target, f.Country) || f.InBattle) return;
        Hop(w, f, target);
    }

    private static void Travel(World w, Formation f)
    {
        if (f.NextRegion < 0 || !w.CanEnterFreely(f.Country, f.NextRegion))
        {
            int next = PathFinder.NextHop(w, f.Country, f.Location, f.Order.Target);
            if (next < 0)
            {
                if (!f.Retreating) Orders.Issue(w, f, OrderKind.Hold, -1, $"No friendly route to {w.Regions[f.Order.Target].Name}.", f.Order.EventId);
                return;
            }
            if (next != f.NextRegion) f.ProgressMeters = 0;
            f.NextRegion = next;
        }
        Hop(w, f, f.NextRegion);
    }

    private static void Hop(World w, Formation f, int next)
    {
        if (f.NextRegion != next)
        {
            f.NextRegion = next;
            f.ProgressMeters = 0;
        }
        f.Entrenchment = 0;
        f.ProgressMeters += Speed(w, f, next);
        int length = w.ConnectionBetween(f.Location, next)!.Def.LengthKm * 1000;
        if (f.ProgressMeters < length) return;

        f.Location = next;
        f.NextRegion = -1;
        f.ProgressMeters = 0;
        if (w.Hostile(f.Country, w.Regions[next].Controller)) Capture(w, f, next);
        if (next != f.Order.Target) return;

        string arrived = f.Order.Kind switch
        {
            OrderKind.Attack => $"Securing {w.Regions[next].Name} after taking it.",
            OrderKind.Retreat => $"Regrouping in {w.Regions[next].Name} after a withdrawal.",
            _ => $"Arrived in {w.Regions[next].Name}. {f.Order.Reason}",
        };
        Orders.Issue(w, f, f.Order.Kind == OrderKind.Retreat ? OrderKind.Rest : OrderKind.Hold, -1, arrived, f.Order.EventId);
    }

    private static void Capture(World w, Formation f, int regionIndex)
    {
        var region = w.Regions[regionIndex];
        int loser = region.Controller;
        // Land belonging to a friend goes back to that friend.
        int winner = w.Friendly(f.Country, region.Owner) ? region.Owner : f.Country;
        bool liberated = winner == region.Owner;

        int infrastructureBefore = region.Infrastructure;
        region.Controller = winner;
        region.Infrastructure = Math.Max(Math.Min(region.Infrastructure, 2000), region.Infrastructure - w.Rules.CaptureInfrastructureDamage);
        region.Fortification /= 2;

        var victim = w.Countries[loser];
        int supportBefore = victim.WarSupport;
        // Land counts for the people who live on it, so that a map of small regions weighs the same as one of large ones.
        var home = w.Countries[region.Owner];
        int worth = home.Population > 0 ? (int)(region.Def.Population * 3500L / home.Population) : 120;
        victim.WarSupport = Fx.Clamp(victim.WarSupport - (region.Owner == loser ? Math.Max(worth, region.Def.Capital ? 1200 : 0) : region.Def.Capital ? 1200 : worth / 3));
        w.Countries[winner].WarSupport = Fx.Clamp(w.Countries[winner].WarSupport + (liberated ? worth : worth / 3));

        var battle = w.BattleIn(regionIndex);
        if (battle is not null) f.Order.EventId = CombatSystem.Win(w, battle, f);
        bool fought = battle is not null;
        int id = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick,
            Kind = liberated ? EventKind.RegionLiberated : EventKind.RegionCaptured,
            Importance = region.Def.Capital ? 3 : 2,
            Headline = liberated && winner != f.Country
                ? $"{w.Countries[f.Country].Name} returns {region.Name} to {w.Countries[winner].Name}"
                : $"{w.Countries[winner].Name} {(liberated ? "retakes" : "captures")} {region.Name}",
            Countries = new[] { f.Country, loser, winner }.Distinct().ToArray(),
            Regions = [regionIndex], Formations = [f.Index],
            Causes =
            [
                new EventCause("Entered by enemy forces", $"{f.Name} arrived and no hostile formation could contest it.", Fx.One),
                fought
                    ? new EventCause("Defenders beaten", "The formations holding the region had been driven out in battle.", 9000)
                    : new EventCause("Left undefended", $"{victim.Name} had no formation in place to hold it.", 9000),
            ],
            Changes =
            [
                new(region.Name, "Control", victim.Name, w.Countries[winner].Name),
                new(region.Name, "Infrastructure", Fx.Percent(infrastructureBefore), Fx.Percent(region.Infrastructure)),
                new(victim.Name, "War support", Fx.Percent(supportBefore), Fx.Percent(victim.WarSupport)),
            ],
            CausedBy = new[] { f.Order.EventId, w.LastControlEvent[regionIndex] }.Where(e => e >= 0).Distinct().ToArray(),
        });
        w.LastControlEvent[regionIndex] = id;
        w.LastControlTick[regionIndex] = w.Tick;
        Overrun(w, regionIndex, f, id);
    }

    /// <summary>Formations still withdrawing when the enemy arrives lose equipment and cohesion.</summary>
    private static void Overrun(World w, int region, Formation by, int captureEvent)
    {
        foreach (var f in w.Formations)
        {
            if (f.Destroyed || f.Location != region || !w.Hostile(f.Country, by.Country)) continue;
            int before = f.Personnel, organization = f.Organization, items = f.Equipment.Sum() + f.Damaged.Sum();
            int lost = f.Personnel * 15 / 100;
            f.Personnel -= lost;
            w.Countries[f.Country].Casualties += lost;
            for (int i = 0; i < f.Equipment.Count; i++)
            {
                f.Equipment[i] -= f.Equipment[i] * 25 / 100;
                f.Damaged[i] = 0; // Vehicles awaiting repair are abandoned.
            }
            f.Organization = Fx.Clamp(f.Organization - 1500);
            f.Order.EventId = w.Events.Add(new SimEvent
            {
                Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.FormationOverrun, Importance = 2,
                Headline = $"{f.Name} is overrun leaving {w.Regions[region].Name}",
                Countries = [f.Country, by.Country], Regions = [region], Formations = [f.Index, by.Index],
                Causes = [new EventCause("Caught withdrawing", $"{by.Name} arrived before this formation had left.", Fx.One)],
                Changes =
                [
                    new(f.Def.ShortName, "Personnel", Fx.Number(before), Fx.Number(f.Personnel)),
                    new(f.Def.ShortName, "Equipment, including in repair", Fx.Number(items), Fx.Number(f.Equipment.Sum())),
                    new(f.Def.ShortName, "Organization", Fx.Percent(organization), Fx.Percent(f.Organization)),
                ],
                CausedBy = [captureEvent],
            });
            f.Order.Reason = $"Overrun by {by.Def.ShortName} while withdrawing. Lost {Fx.Number(lost)} personnel and a quarter of its equipment.";
        }
    }
}
