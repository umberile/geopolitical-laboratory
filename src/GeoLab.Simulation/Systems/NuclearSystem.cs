using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Nuclear weapons as political decisions, once a day. A leadership goes from a threat to use
/// against armies to an all-out attack only as its situation grows desperate, and the enemy's own
/// weapons hold it back. The effects are deliberately coarse: devastation, not fallout or climate.
/// </summary>
public static class NuclearSystem
{
    private const int StrikesPerDay = 2, WeaponsPerStrike = 10;

    internal static void Daily(World w)
    {
        if (!w.HasPolitics) return;
        foreach (var c in w.Countries)
        {
            if (c.NuclearStep != NuclearStep.None && !w.IsAtWar(c.Index) && !w.OpenCrises.Exists(k => k.A == c.Index || k.B == c.Index)) c.NuclearStep = NuclearStep.None;
            if (c.BattlefieldWeapons + c.StrategicWeapons == 0 || !w.IsAtWar(c.Index)) continue;
            Decide(w, c);
            if (c.NuclearStep == NuclearStep.Battlefield) StrikeArmies(w, c);
        }
    }

    /// <summary>How desperate the war looks, and what weighs against using nuclear weapons.</summary>
    public static (int Pressure, int Restraint, List<EventCause> Reasons) Weigh(World w, Country c)
    {
        var enemies = w.Countries.Where(e => w.AtWar[c.Index, e.Index]).ToList();
        int own = PoliticsSystem.Occupied(w, c.Index), allied = 0, whose = -1;
        foreach (var o in w.Countries)
        {
            if (o == c || !w.FightsBeside(c.Index, o.Index)) continue;
            int share = (int)Fx.Mul(PoliticsSystem.Occupied(w, o.Index), c.AllianceCommitment);
            if (share > allied) (allied, whose) = (share, o.Index);
        }
        var capital = w.Regions.FirstOrDefault(r => r.Def.Capital && r.Owner == c.Index && r.Controller != r.Owner) ?? w.Regions.FirstOrDefault(r => r.Def.Capital && w.AtWar[c.Index, r.Controller] && r.Owner != r.Controller && w.FightsBeside(c.Index, r.Owner));
        var step = enemies.Select(e => e.NuclearStep).DefaultIfEmpty(NuclearStep.None).Max();
        int losses = c.InitialPersonnel == 0 ? 0 : (int)Math.Min(Fx.One, c.CasualtiesInWar * Fx.One / c.InitialPersonnel);
        List<EventCause> reasons =
        [
            new("Homeland overrun", $"{Fx.Percent(own)} of its people lived under enemy control.", own * 12 / 10),
            new("Ally overrun", whose < 0 ? "" : $"{Fx.Percent(PoliticsSystem.Occupied(w, whose))} of the people of {w.Countries[whose].Name} lived under enemy control.", allied * 14 / 10),
            new("Capital lost", capital is null ? "" : $"{capital.Name} was in enemy hands.", capital is null ? 0 : capital.Owner == c.Index ? 2500 : 1000),
            new("Army being destroyed", $"{Fx.Percent(losses)} of its soldiers were lost.", losses * 3 / 10),
            new("Outmatched on the ground", $"Believed odds were {Fx.Times(c.PerceivedRatio)} to 1.", c.PerceivedRatio < 6000 ? 1000 : 0),
            new("Enemy use of nuclear weapons", step == NuclearStep.AllOut ? "The enemy had launched an all-out attack." : "The enemy had already used them.", step switch { NuclearStep.AllOut => 12_000, NuclearStep.Battlefield => 5000, _ => 0 }),
        ];
        bool answer = enemies.Exists(e => e.BattlefieldWeapons + e.StrategicWeapons > 0);
        // Once the enemy has crossed the line, half of what held a country back is gone.
        int restraint = step >= NuclearStep.Battlefield ? c.Def.NuclearRestraint * 7 / 10 : c.Def.NuclearRestraint + (answer ? 1500 : 0);
        restraint = (int)Fx.Mul(restraint, 11_000 - c.Aggression * 2L / 10);
        return (reasons.Sum(r => r.Weight), restraint, CombatModel.Strongest(reasons.Where(r => r.Weight > 0), 4));
    }

    /// <summary>What must weigh against attacking cities on top of everything else, above all that the enemy can do the same.</summary>
    public static int AllOutRestraint(World w, Country c) =>
        8000 + (w.Countries.Any(e => w.AtWar[c.Index, e.Index] && e.StrategicWeapons > 0) ? w.Rules.AssuredDestruction : 0);

    private static void Decide(World w, Country c)
    {
        var (pressure, restraint, reasons) = Weigh(w, c);
        if (reasons.Count == 0) return;
        // Allies take such steps one after another: each waits a day to see what the last one brought.
        if (w.Countries.Any(o => o != c && o.NuclearStep != NuclearStep.None && o.NuclearTick == w.Tick && w.FightsBeside(c.Index, o.Index))) return;
        if (c.NuclearStep == NuclearStep.None && pressure * 2 >= restraint) Threaten(w, c, reasons, []);
        if (c.NuclearStep == NuclearStep.Threat && w.Tick > c.NuclearTick && c.BattlefieldWeapons >= WeaponsPerStrike && pressure >= restraint)
        {
            Take(w, c, NuclearStep.Battlefield, $"{c.Name} decides to use nuclear weapons", reasons, []);
            foreach (var o in w.Countries)
            {
                if (o == c || w.Allied[c.Index, o.Index]) continue;
                w.Opinions[c.Index, o.Index] = w.Opinions[o.Index, c.Index] = Fx.Clamp(w.Opinions[c.Index, o.Index] - 2000);
            }
            c.Stability = Fx.Clamp(c.Stability - 500);
        }
        else if (c.NuclearStep == NuclearStep.Battlefield && c.StrategicWeapons > 0 && w.Tick - c.NuclearTick >= 72 && pressure >= restraint + AllOutRestraint(w, c))
        {
            LaunchEverything(w, c, reasons, []);
        }
    }

    /// <summary>A leader raising the stakes in a dangerous crisis may point at the arsenal.</summary>
    internal static void ConsiderThreatInCrisis(World w, Country c, int rival, int because)
    {
        int tension = w.Tension(c.Index, rival);
        if (c.NuclearStep != NuclearStep.None || c.BattlefieldWeapons + c.StrategicWeapons == 0 || tension < 8000) return;
        Threaten(w, c, [new("Crisis", $"Tension with {w.Countries[rival].Name} stood at {Fx.Percent(tension)}.", Fx.One)], [because]);
        PoliticsSystem.Strain(w, c.Index, rival, 300, 0, c.NuclearEvent);
    }

    private static void Threaten(World w, Country c, List<EventCause> reasons, int[] causedBy) =>
        Take(w, c, NuclearStep.Threat, $"{c.Name} threatens to use nuclear weapons", reasons, causedBy);

    private static void Take(World w, Country c, NuclearStep step, string headline, List<EventCause> reasons, int[] causedBy)
    {
        var before = c.NuclearStep;
        int prompt = c.NuclearEvent;
        c.NuclearStep = step;
        c.NuclearTick = w.Tick;
        int war = w.OpenWars.Find(k => k.Attackers.Contains(c.Index) || k.Defenders.Contains(c.Index))?.StartEvent ?? -1;
        int[] follows = [.. causedBy, .. before != NuclearStep.None && prompt >= 0 ? [prompt] : war >= 0 ? new[] { war } : []];
        c.NuclearEvent = PoliticsSystem.Tell(w, step == NuclearStep.Threat ? EventKind.NuclearThreat : EventKind.NuclearStrike, 3, headline, [c.Index], reasons,
            [new(c.Name, "Nuclear escalation", Label(before), Label(step))], [.. follows.Distinct()]);
    }

    public static string Label(NuclearStep step) => step switch { NuclearStep.Threat => "Threatened", NuclearStep.Battlefield => "Used against armies", NuclearStep.AllOut => "All-out attack", _ => "None" };

    // ---- Against armies ---------------------------------------------------------------------

    private static void StrikeArmies(World w, Country c)
    {
        var (pressure, restraint, _) = Weigh(w, c);
        if (pressure * 10 < restraint * 6) return; // The danger that justified it has passed.
        int struck = -1;
        for (int i = 0; i < StrikesPerDay && c.BattlefieldWeapons >= WeaponsPerStrike; i++)
        {
            int best = -1;
            long bestScore = 0;
            for (int r = 0; r < w.Regions.Length; r++)
            {
                var region = w.Regions[r];
                if (r == struck || !w.AtWar[c.Index, region.Controller] || region.Devastation >= 5000) continue;
                // Leaders hesitate to destroy their own land, or that of a friend.
                long score = c.EnemyEstimate[r] * (region.Owner == c.Index ? 3 : w.Friendly(c.Index, region.Owner) ? 6 : 10);
                if (score > bestScore) (best, bestScore) = (r, score);
            }
            if (best < 0) return;
            struck = best;
            c.BattlefieldWeapons -= WeaponsPerStrike;
            var target = w.Regions[best];
            string infrastructure = Fx.Percent(target.Infrastructure);
            var (soldiers, civilians) = Hit(w, best, w.Rules.StrikeDevastation, c);
            PoliticsSystem.Tell(w, EventKind.NuclearStrike, 3, $"{c.Name} strikes {target.Name} with nuclear weapons", [c.Index, target.Controller, .. target.Owner != target.Controller ? new[] { target.Owner } : []],
                [new("Enemy forces concentrated", $"Its commanders believed an enemy force with a strength of {Fx.Number(c.EnemyEstimate[best])} stood in {target.Name}.", Fx.One)],
                [new("Soldiers", "Lost", "0", Fx.Number(soldiers)), new("Civilians", "Killed", "0", Fx.Number(civilians)), new(target.Name, "Infrastructure", infrastructure, Fx.Percent(target.Infrastructure))], [c.NuclearEvent], [best]);
        }
    }

    /// <summary>Destroys part of a region and of everything in it, whoever it belongs to.</summary>
    private static (long Soldiers, long Civilians) Hit(World w, int index, int devastation, Country by)
    {
        var region = w.Regions[index];
        int added = (int)Fx.Mul(Fx.One - region.Devastation, devastation);
        long civilians = Fx.Mul(Fx.Mul(region.Def.Population, added), 1500);
        region.Devastation = Fx.Clamp(region.Devastation + added);
        region.Infrastructure = (int)Fx.Mul(region.Infrastructure, Fx.One - Math.Min(9500, devastation * 2));
        region.Fortification /= 2;
        w.Countries[region.Owner].CivilianDeaths += civilians;
        // The shock grows with the share of the country that was hit, up to a limit.
        var owner = w.Countries[region.Owner];
        owner.WarSupport = Fx.Clamp(owner.WarSupport - (owner.Population == 0 ? devastation / 5 : Math.Min(devastation / 5, devastation * 5L * region.Def.Population / owner.Population)));
        long soldiers = 0;
        int loss = Math.Min(9000, w.Rules.StrikeLoss * devastation / w.Rules.StrikeDevastation);
        foreach (var f in w.Formations)
        {
            if (f.Destroyed || f.Location != index) continue;
            int lost = (int)Fx.Mul(f.Personnel, loss);
            f.Personnel -= lost;
            soldiers += lost;
            w.Countries[f.Country].Casualties += lost;
            for (int i = 0; i < f.Equipment.Count; i++) f.Equipment[i] -= (int)Fx.Mul(f.Equipment[i], loss);
            f.Organization = Fx.Clamp(f.Organization - loss * 3 / 2);
            f.Morale = Fx.Clamp(f.Morale - 2000);
            if (f.Manning >= 500) continue;
            soldiers += f.Personnel;
            WithdrawalSystem.Destroy(w, f, "is wiped out", [new("Nuclear strike", $"{by.Name} used nuclear weapons against {region.Name}.", Fx.One)], [by.NuclearEvent]);
        }
        foreach (var a in w.Wings) if (!a.Destroyed && a.Base == index) AirSystem.Lose(w, a, loss, [new("Nuclear strike", $"Its base in {region.Name} was hit.", Fx.One)], by.NuclearEvent);
        return (soldiers, civilians);
    }

    // ---- All-out attack ---------------------------------------------------------------------

    /// <summary>Sends everything against every enemy. Those who can answer do so in the same hour.</summary>
    internal static void LaunchEverything(World w, Country c, List<EventCause> reasons, int[] causedBy)
    {
        Take(w, c, NuclearStep.AllOut, $"{c.Name} launches an all-out nuclear attack", reasons, causedBy);
        var enemies = w.Countries.Where(e => w.AtWar[c.Index, e.Index]).ToList();
        int arsenal = c.StrategicWeapons;
        c.StrategicWeapons = 0;
        long people = enemies.Sum(e => Math.Max(1, e.Population));
        long killed = 0;
        int left = arsenal;
        var hit = new List<int>();
        foreach (var e in enemies)
        {
            long before = e.CivilianDeaths;
            int share = Math.Min(left, Math.Max(5, (int)(arsenal * Math.Max(1, e.Population) / people)));
            left -= share;
            // Part goes to the regions on the map, by where people live, and the rest to the homeland beyond it.
            int here = e.Population == 0 ? share : (int)(share * e.PeopleOnMap / e.Population);
            int unspent = here;
            foreach (var r in w.Regions.Where(r => r.Owner == e.Index && w.AtWar[c.Index, r.Controller]).OrderByDescending(r => r.Def.Industry).ThenBy(r => r.Index))
            {
                // A region takes one weapon for every 400,000 people.
                unspent -= Math.Max(1, r.Def.Population / 400_000);
                if (unspent < 0) break;
                Hit(w, r.Index, Math.Min(9000, w.Rules.StrikeDevastation * 3), c);
                hit.Add(r.Index);
            }
            long beyond = e.Population - e.PeopleOnMap;
            if (beyond > 0)
            {
                // About 8 million people live around the targets of a hundred warheads.
                int added = (int)Math.Min(8500, (share - here) * 800_000_000L / beyond);
                added = (int)Fx.Mul(Fx.One - e.HomelandDevastation, added);
                e.HomelandDevastation = Fx.Clamp(e.HomelandDevastation + added);
                e.CivilianDeaths += Fx.Mul(Fx.Mul(beyond, added), 3500);
            }
            e.WarSupport = Fx.Clamp(e.WarSupport - 2500);
            killed += e.CivilianDeaths - before;
        }
        PoliticsSystem.Tell(w, EventKind.NuclearStrike, 3, $"The attack by {c.Name} kills {Fx.Number(killed)} civilians", [c.Index, .. enemies.Select(e => e.Index)],
            [new("All-out attack", $"{Fx.Number(arsenal)} weapons were launched. {hit.Count} {(hit.Count == 1 ? "region" : "regions")} on the map {(hit.Count == 1 ? "was" : "were")} hit.", Fx.One)], causedBy: [c.NuclearEvent], regions: [.. hit]);
        foreach (var e in enemies)
        {
            if (e.NuclearStep == NuclearStep.AllOut) continue;
            e.StrategicWeapons = e.StrategicWeapons * 7 / 10; // What survived, or was launched on warning.
            if (e.StrategicWeapons == 0) continue;
            LaunchEverything(w, e, [new("Retaliation", $"{c.Name} had attacked it with everything it had.", Fx.One)], [c.NuclearEvent]);
        }
    }
}
