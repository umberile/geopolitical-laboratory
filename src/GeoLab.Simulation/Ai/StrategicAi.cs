using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Ai;

/// <summary>
/// National leadership, once a day: how hard to press the war and what for. Every country decides
/// for itself. Allies count only as far as this country believes in the alliance.
/// </summary>
internal static class StrategicAi
{
    public static void Review(World w, Country c)
    {
        if (!w.IsAtWar(c.Index))
        {
            SetStance(w, c, Stance.AtPeace, [new EventCause("No war", "The country is not at war.", Fx.One)]);
            c.Objective = -1;
            return;
        }

        long own = 0, allied = 0, organization = 0;
        int active = 0;
        var daily = new long[c.Supplies.Count];
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            if (f.Country == c.Index)
            {
                own += CombatModel.PlanningPower(w, f, attacking: true);
                organization += f.Organization;
                active++;
                for (int i = 0; i < daily.Length; i++) daily[i] += f.Type.Combat[i] * 1000L;
            }
            else if (w.Allied[c.Index, f.Country] && w.IsAtWar(f.Country))
            {
                allied += CombatModel.PlanningPower(w, f, attacking: true);
            }
        }
        long enemy = Fx.Mul(c.EnemyEstimate.Sum(), w.Rules.AssumedEnemyCondition);
        // Leaders weigh new reports against what they already believed, so one bad estimate changes little.
        int reported = Math.Min(100_000, Fx.Ratio(own + Fx.Mul(allied, c.AllianceCommitment), enemy));
        c.PerceivedRatio = c.Stance == Stance.AtPeace ? reported : (c.PerceivedRatio * 3 + reported) / 4;
        int averageOrganization = active == 0 ? 0 : (int)(organization / active);
        int scarcest = -1, stockDays = int.MaxValue;
        for (int i = 0; i < daily.Length; i++)
        {
            if (daily[i] == 0 || Fx.Ratio(c.Supplies[i], daily[i]) >= stockDays) continue;
            scarcest = i;
            stockDays = Fx.Ratio(c.Supplies[i], daily[i]);
        }

        // Bold leaders attack at worse odds. A country already attacking accepts slightly more risk.
        int wanted = 16_000 - Fx.Lerp(0, 10_000, c.Aggression) - (c.Stance == Stance.Offensive ? 1000 : 0);
        bool offensive = c.PerceivedRatio >= wanted;
        int wantedLocally = wanted * 3 / 4 - (c.Stance == Stance.Limited ? 1000 : 0);
        bool limited = c.PerceivedRatio >= wantedLocally;

        var causes = new List<EventCause>
        {
            new("Balance of forces", $"Believed to be {Fx.Times(c.PerceivedRatio)} to 1. This leadership wants {Fx.Times(wanted)} for an offensive and {Fx.Times(wantedLocally)} for local attacks.", 8000),
        };
        Stance stance = offensive ? Stance.Offensive : limited ? Stance.Limited : Stance.Defensive;
        void Restrain(bool when, Stance most, string factor, string detail)
        {
            if (!when) return;
            causes.Add(new EventCause(factor, detail, Fx.One));
            if (stance > most) stance = most;
        }
        // Resuming takes a clear margin, so policy does not flicker around a threshold.
        int margin = c.Stance >= Stance.Limited ? 0 : 700;
        int offensiveMargin = c.Stance == Stance.Offensive ? 0 : 700;
        Restrain(active == 0, Stance.Defensive, c.InitialPersonnel == 0 ? "No army" : "No forces left", c.InitialPersonnel == 0 ? "It has no formations." : "Every formation has been lost.");
        Restrain(scarcest >= 0 && stockDays < 20_000 + margin * 10, Stance.Defensive, "National stocks low", scarcest < 0 ? "" : $"Reserves of {w.Scenario.Supplies[scarcest].Name.ToLowerInvariant()} would last {Fx.Times(stockDays)} days of full combat.");
        Restrain(c.WarSupport < 3000 + margin, Stance.Defensive, "Public support failing", $"War support is {Fx.Percent(c.WarSupport)}.");
        Restrain(c.WarSupport < 4500 + offensiveMargin, Stance.Limited, "Public support weak", $"War support is {Fx.Percent(c.WarSupport)}.");
        Restrain(active > 0 && averageOrganization < 5000 + offensiveMargin, Stance.Limited, "Army worn down", $"Average organization is {Fx.Percent(averageOrganization)}.");

        SetStance(w, c, stance, CombatModel.Strongest(causes, 4));
        ChooseObjective(w, c);
    }

    private static void SetStance(World w, Country c, Stance stance, List<EventCause> causes)
    {
        c.StanceReason = $"{causes[0].Factor}: {causes[0].Detail}";
        if (c.Stance == stance) return;
        var before = c.Stance;
        c.Stance = stance;
        c.StanceEvent = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.StanceChanged, Importance = w.Tick == 0 ? 1 : 3,
            Headline = stance switch
            {
                Stance.Offensive => $"{c.Name} goes on the offensive",
                Stance.Limited => $"{c.Name} limits itself to local attacks",
                Stance.Defensive => $"{c.Name} goes on the defensive",
                _ => $"{c.Name} stands down",
            },
            Countries = [c.Index], Causes = causes,
            Changes = [new(c.Name, "Stance", Label(before), Label(stance))],
        });
    }

    private static string Label(Stance s) => s == Stance.AtPeace ? "At peace" : s.ToString();

    private static void ChooseObjective(World w, Country c)
    {
        var starts = w.Regions.Where(r => w.CanEnterFreely(c.Index, r.Index) && w.IsFrontFor(r.Index, c.Index)).Select(r => r.Index);
        var (distance, _) = PathFinder.Explore(w, starts, (from, link) => AdvanceCost(w, c, from, link));

        int best = -1;
        long bestScore = 0;
        string why = "";
        for (int r = 0; r < w.Regions.Length; r++)
        {
            var region = w.Regions[r];
            if (!w.Hostile(c.Index, region.Controller) || distance[r] == PathFinder.Unreachable) continue;
            int claim = c.Def.Objectives.FirstOrDefault(o => o.Region == region.Def.Id)?.Priority ?? 0;
            int home = region.Owner == c.Index ? 7000 + (region.Def.Capital ? 3000 : 0) : 0;
            // An ally's land matters as much as the alliance does.
            int allied = home == 0 && w.Friendly(c.Index, region.Owner) ? Fx.Lerp(0, 7000 + (region.Def.Capital ? 3000 : 0), c.AllianceCommitment) : 0;
            int value = Math.Max(claim, Math.Max(home, allied));
            if (value == 0) continue;
            long score = value * 1_000_000L / (20_000 + distance[r]);
            if (r == c.Objective) score = score * 13 / 10; // Do not abandon a goal over a small difference.
            if (score <= bestScore) continue;
            bestScore = score;
            best = r;
            why = value == home ? "It is national territory under occupation." : value == allied ? $"It belongs to an ally, {w.Countries[region.Owner].Name}." : $"The scenario gives it {Fx.Percent(claim)} priority for {c.Name}.";
        }

        if (best == c.Objective) return;
        int before = c.Objective;
        c.Objective = best;
        if (best < 0) return;
        // Name the change that prompted this, but only where there clearly was one.
        int prompt = -1;
        EventCause? change = null;
        if (w.Regions[best].Owner == c.Index && w.LastControlEvent[best] >= 0)
        {
            prompt = w.LastControlEvent[best];
            change = new EventCause("Homeland lost", $"{w.Regions[best].Name} had fallen into enemy hands.", 8000);
        }
        else if (w.Friendly(c.Index, w.Regions[best].Owner) && w.LastControlEvent[best] >= 0)
        {
            prompt = w.LastControlEvent[best];
            change = new EventCause("Ally's land lost", $"{w.Regions[best].Name} had fallen into enemy hands.", 8000);
        }
        else if (before >= 0 && !w.Hostile(c.Index, w.Regions[before].Controller))
        {
            prompt = w.LastControlEvent[before];
            change = new EventCause("Previous goal settled", $"{w.Regions[before].Name} was no longer in enemy hands.", 8000);
        }
        else if (before >= 0)
        {
            change = new EventCause("Better prospects", $"The way there looked easier than the way to {w.Regions[before].Name}.", 8000);
        }
        c.ObjectiveEvent = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.ObjectiveChosen, Importance = 1,
            Headline = $"{c.Name} sets its sights on {w.Regions[best].Name}",
            Countries = [c.Index], Regions = [best],
            Causes =
            [
                new EventCause("Strategic value", why, Fx.One),
                new EventCause("Within reach", $"The road there is about {distance[best] / 100} km after allowing for terrain and defenders.", 6000),
                .. change is null ? Array.Empty<EventCause>() : [change],
            ],
            Changes = [new(c.Name, "Objective", before < 0 ? "None" : w.Regions[before].Name, w.Regions[best].Name)],
            CausedBy = prompt >= 0 ? [prompt] : [],
        });
    }

    /// <summary>Travel cost through friendly or enemy land, dearer where the enemy is believed strong.</summary>
    public static long AdvanceCost(World w, Country c, int from, Link link)
    {
        int controller = w.Regions[link.Region].Controller;
        bool enemy = w.Hostile(c.Index, controller);
        if (!enemy && !w.Friendly(c.Index, controller)) return -1;
        return PathFinder.TravelCost(w, from, link) + (enemy ? 3000 + c.EnemyEstimate[link.Region] / 3 : 0);
    }
}
