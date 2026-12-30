using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Resolves opposed attacks one hour at a time. Attackers stay in their own region and press into
/// the target; a battle lasts until one side gives way for a recorded reason.
/// </summary>
internal static class CombatSystem
{
    private readonly record struct Engaged(Formation Formation, long Power, int[] Factors);

    public static void Step(World w)
    {
        // Fighting can cancel attack orders but never adds one, so this list only shrinks from here.
        var ordered = new List<Formation>();
        var places = new SortedSet<int>(w.Ongoing.Select(b => b.Region));
        foreach (var f in w.Formations)
        {
            f.InBattle = false;
            if (f.Destroyed || f.Order.Kind != OrderKind.Attack) continue;
            ordered.Add(f);
            places.Add(f.Order.Target);
        }

        foreach (int region in places)
        {
            var attackers = ordered.FindAll(f => !f.Destroyed && f.Order.Kind == OrderKind.Attack && f.Order.Target == region &&
                w.ConnectionBetween(f.Location, region) is not null);
            var defenders = new List<Formation>();
            foreach (var f in w.FormationsIn(region))
            {
                if (!f.Retreating && attackers.Exists(a => w.Hostile(a.Country, f.Country))) defenders.Add(f);
            }

            // An attacker at peace with every defender has no part in the fighting.
            if (defenders.Count > 0) attackers.RemoveAll(a => !defenders.Exists(d => w.Hostile(a.Country, d.Country)));

            var battle = w.BattleIn(region);
            if (attackers.Count == 0)
            {
                if (battle is not null) EndAbandoned(w, battle);
                continue;
            }
            if (defenders.Count == 0)
            {
                // The way is open. The battle is won once someone takes the region.
                if (battle is not null) battle.Breakthrough = true;
                continue;
            }
            battle ??= Begin(w, region, attackers, defenders);
            Fight(w, battle, attackers, defenders);
        }
    }

    private static Battle Begin(World w, int region, List<Formation> attackers, List<Formation> defenders)
    {
        var battle = new Battle(CombatModel.FactorCount(w)) { Id = w.NextBattleId++, Region = region, StartTick = w.Tick };
        battle.StartEvent = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.BattleBegan, Importance = 2,
            Headline = $"Battle for {w.Regions[region].Name} begins",
            Countries = CountriesOf(attackers.Concat(defenders)),
            Regions = [region, .. attackers.Select(a => a.Location).Distinct()],
            Formations = attackers.Concat(defenders).Select(f => f.Index).ToArray(),
            Causes =
            [
                new EventCause("Attack order", $"{Names(w, attackers)} sent {Count(attackers.Count)} to take {w.Regions[region].Name}.", Fx.One),
                new EventCause("Region defended", $"{Count(defenders.Count)} of {Names(w, defenders)} stood in the way.", 5000),
            ],
            CausedBy = attackers.Select(a => a.Order.EventId).Where(e => e >= 0).Distinct().ToArray(),
        });
        w.Ongoing.Add(battle);
        return battle;
    }

    private static void Fight(World w, Battle b, List<Formation> attackers, List<Formation> defenders)
    {
        var region = w.Regions[b.Region];
        var rules = w.Rules;
        foreach (var f in attackers) f.InBattle = true;
        foreach (var f in defenders) f.InBattle = true;

        var attack = Line(w, attackers, b.Region, attacking: true);
        var defense = Line(w, defenders, b.Region, attacking: false);

        // Pressing from several regions at once splits the defence.
        int directions = attack.Select(e => e.Formation.Location).Distinct().Count();
        int flanking = Fx.One + Math.Min(directions - 1, 3) * rules.FlankBonus;
        int together = CombatModel.Coordination(w, attack.Select(e => e.Formation)), holding = CombatModel.Coordination(w, defense.Select(e => e.Formation));
        foreach (var e in attack) (e.Factors[(int)CombatFactor.Flanking], e.Factors[(int)CombatFactor.Coordination]) = (flanking, together);
        foreach (var e in defense) e.Factors[(int)CombatFactor.Coordination] = holding;

        int attackLuck = Fx.One + w.Random.Range(RandomStream.AttackFriction, w.Tick, b.Region, 0, -rules.Friction, rules.Friction);
        int defenseLuck = Fx.One + w.Random.Range(RandomStream.DefenseFriction, w.Tick, b.Region, 0, -rules.Friction, rules.Friction);
        b.AttackPower = Math.Max(1, Fx.Mul(Fx.Mul(attack.Sum(e => e.Power), flanking), together));
        b.DefensePower = Math.Max(1, Fx.Mul(defense.Sum(e => e.Power), holding));
        int above = Fx.One + Math.Min(rules.MaxAirSupport, Fx.Ratio(b.AttackSupport, b.AttackPower)), against = Fx.One + Math.Min(rules.MaxAirSupport, Fx.Ratio(b.DefenseSupport, b.DefensePower));
        foreach (var e in attack) e.Factors[(int)CombatFactor.Air] = above;
        foreach (var e in defense) e.Factors[(int)CombatFactor.Air] = against;
        (b.AttackPower, b.DefensePower) = (Fx.Mul(b.AttackPower, above), Fx.Mul(b.DefensePower, against));
        b.Ratio = Fx.Ratio(b.AttackPower, b.DefensePower);
        b.AttackFactors = Average(attack);
        b.DefenseFactors = Average(defense);
        b.Attackers = attackers.Select(f => f.Index).ToArray();
        b.Defenders = defenders.Select(f => f.Index).ToArray();
        b.AllAttackers.AddRange(b.Attackers.Except(b.AllAttackers).ToArray());
        b.AllDefenders.AddRange(b.Defenders.Except(b.AllDefenders).ToArray());
        b.AttackPowerSum += b.AttackPower;
        b.DefensePowerSum += b.DefensePower;
        for (int i = 0; i < b.AttackFactors.Count; i++)
        {
            b.AttackFactorSum[i] += b.AttackFactors[i];
            b.DefenseFactorSum[i] += b.DefenseFactors[i];
        }
        b.Hours++;
        b.Breakthrough = false;
        b.UnfavorableHours = b.Ratio < rules.AbandonAttackRatio ? b.UnfavorableHours + 1 : 0;

        int onDefender = Fx.Clamp(Fx.Mul(b.Ratio, attackLuck), 2000, 35_000);
        int onAttacker = Fx.Clamp(Fx.Mul(Fx.Ratio(b.DefensePower, b.AttackPower), defenseLuck), 2000, 35_000);
        foreach (var e in defense) b.DefenderLosses += Damage(w, e.Formation, onDefender);
        foreach (var e in attack) b.AttackerLosses += Damage(w, e.Formation, onAttacker);

        region.Infrastructure = Math.Max(Math.Min(region.Infrastructure, 2500), region.Infrastructure - rules.BattleInfrastructureDamage);
        region.Fortification = Math.Max(0, region.Fortification - rules.BattleInfrastructureDamage / 2);

        foreach (var f in defenders) if (!Shattered(w, b, f, attacking: false)) ConsiderRetreat(w, b, f);
        foreach (var f in attackers) if (!Shattered(w, b, f, attacking: true)) ConsiderAbandoning(w, b, f);
    }

    /// <summary>Below a twentieth of its strength a formation no longer exists as one.</summary>
    private static bool Shattered(World w, Battle b, Formation f, bool attacking)
    {
        if (f.Manning >= 500) return false;
        var cause = new EventCause("Losses", $"Only {Fx.Number(f.Personnel)} of {Fx.Number(f.Template.Personnel)} people were left.", 20_000);
        if (attacking) b.AttackerLosses += f.Personnel;
        else b.DefenderLosses += f.Personnel;
        b.OutcomeEvents.Add(WithdrawalSystem.Destroy(w, f, "is wiped out", [cause], [b.StartEvent]));
        return true;
    }

    /// <summary>Picks the strongest formations up to the frontage. The rest wait in reserve.</summary>
    private static List<Engaged> Line(World w, List<Formation> side, int region, bool attacking)
    {
        var all = side.Select(f =>
        {
            var factors = new int[CombatModel.FactorCount(w)];
            long power = attacking ? CombatModel.AttackPower(w, f, region, factors) : CombatModel.DefensePower(w, f, factors);
            return new Engaged(f, power, factors);
        });
        int width = w.Rules.TerrainFrontage[(int)w.Regions[region].Def.Terrain];
        return all.OrderByDescending(e => e.Power).ThenBy(e => e.Formation.Index).Take(width).ToList();
    }

    private static int[] Average(List<Engaged> line)
    {
        var result = new int[line[0].Factors.Length];
        for (int i = 0; i < result.Length; i++) result[i] = (int)(line.Sum(e => (long)e.Factors[i]) / line.Count);
        return result;
    }

    /// <summary>Applies one hour of losses and returns the personnel lost.</summary>
    private static int Damage(World w, Formation f, int intensity)
    {
        var rules = w.Rules;
        f.Organization = Fx.Clamp(f.Organization - Fx.Mul(rules.OrganizationLoss, intensity));
        f.Morale = Fx.Clamp(f.Morale - Fx.Mul(9, intensity));
        f.Fatigue = Fx.Clamp(f.Fatigue + rules.FatigueCombat);
        f.Experience = Fx.Clamp(f.Experience + 3);

        int personnel = TakeLoss(f, f.Equipment.Count, f.Personnel, Fx.Mul(rules.PersonnelLoss, intensity));
        f.Personnel -= personnel;
        w.Countries[f.Country].Casualties += personnel;
        for (int i = 0; i < f.Equipment.Count; i++)
        {
            int lost = TakeLoss(f, i, f.Equipment[i], Fx.Mul(rules.EquipmentLoss, intensity));
            f.Equipment[i] -= lost;
            f.Damaged[i] += (int)Fx.Mul(lost, rules.RepairableShare);
        }
        return personnel;
    }

    private static int TakeLoss(Formation f, int slot, int amount, long rate)
    {
        long scaled = amount * rate + f.LossRemainder[slot];
        int whole = (int)Math.Min(amount, scaled / Fx.One);
        f.LossRemainder[slot] = scaled % Fx.One;
        return whole;
    }

    private static void ConsiderRetreat(World w, Battle b, Formation f)
    {
        // Confident formations hold on longer.
        int breaking = w.Rules.RetreatOrganization + (5000 - f.Morale) / 4;
        if (f.Organization > breaking) return;

        int refuge = WithdrawalSystem.FindRefuge(w, f);
        if (refuge < 0)
        {
            // Nowhere to go: fight on until cohesion is gone.
            if (f.Organization > 400) return;
            var trapped = CombatModel.ExplainHour(w, b);
            trapped.Insert(0, new EventCause("Encircled", "No neighbouring region was in friendly hands.", 20_000));
            b.DefenderLosses += f.Personnel;
            b.OutcomeEvents.Add(WithdrawalSystem.Destroy(w, f, "surrenders", trapped, [b.StartEvent]));
            return;
        }

        var causes = CombatModel.ExplainHour(w, b);
        causes.Insert(0, new EventCause("Organization broken",
            $"Fell to {Fx.Percent(f.Organization)}, below the {Fx.Percent(breaking)} this formation could bear.", 15_000));
        b.OutcomeEvents.Add(WithdrawalSystem.Retreat(w, f, refuge, causes, [b.StartEvent]));
    }

    private static void ConsiderAbandoning(World w, Battle b, Formation f)
    {
        if (f.Order.Kind != OrderKind.Attack) return; // Already retreating from its own region.
        EventCause? cause = null;
        if (f.Organization < w.Rules.AbandonAttackOrganization)
        {
            cause = new EventCause("Assault force exhausted", $"{f.Def.ShortName} fell to {Fx.Percent(f.Organization)} organization.", 14_000);
        }
        else if (Exhausted(w, f) is var gone and >= 0)
        {
            string name = w.Scenario.Supplies[gone].Name.ToLowerInvariant();
            cause = new EventCause($"Out of {name}", $"{f.Def.ShortName} had {Hours(f.SupplyDays(gone))} hours of {name} left. {f.SupplyConstraint}".TrimEnd(), 16_000);
        }
        else if (b.UnfavorableHours >= w.Rules.AbandonAttackHours)
        {
            cause = new EventCause("No prospect of success", $"Attacking power stayed below {Fx.Percent(w.Rules.AbandonAttackRatio)} of the defence for {b.UnfavorableHours} hours.", 13_000);
        }
        if (cause is null) return;
        b.AttackerQuits.Add(cause);
        Orders.Issue(w, f, OrderKind.Hold, -1, $"Broke off the attack on {w.Regions[b.Region].Name}. {cause.Factor}: {cause.Detail}", b.StartEvent);
    }

    /// <summary>The first supply too low to go on attacking with, or -1.</summary>
    private static int Exhausted(World w, Formation f)
    {
        for (int i = 0; i < f.Supplies.Count; i++) if (f.SupplyDays(i) < w.Scenario.Supplies[i].DaysToAbandon) return i;
        return -1;
    }

    /// <summary>Closes the battle for a region its attackers have just entered.</summary>
    public static int Win(World w, Battle b, Formation by)
    {
        w.Ongoing.Remove(b);
        var involved = Involved(b);
        var causes = CombatModel.ExplainBattle(w, b, attackerLost: false);
        if (causes.Count == 0) causes.Add(new EventCause("Defence worn down", $"Evenly matched forces fought for {b.Hours} hours until the defenders gave way.", Fx.One));
        int won = w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.BattleWon, Importance = 2,
            Headline = $"{w.Countries[by.Country].Name} wins the battle for {w.Regions[b.Region].Name}",
            Countries = CountriesOf(involved.Select(i => w.Formations[i]).Prepend(by)), Regions = [b.Region], Formations = involved,
            Causes = causes,
            Changes = Losses(b),
            CausedBy = [b.StartEvent, .. b.OutcomeEvents],
        });
        foreach (var f in w.Formations)
        {
            if (f.Destroyed || f.Order.Kind != OrderKind.Attack || f.Order.Target != b.Region) continue;
            f.Morale = Fx.Clamp(f.Morale + 400);
            f.Order.EventId = won;
        }
        return won;
    }

    private static void EndAbandoned(World w, Battle b)
    {
        w.Ongoing.Remove(b);
        var involved = Involved(b);
        // What made the attackers stop comes first, then the conditions that wore them down.
        var causes = CombatModel.Strongest(b.AttackerQuits.DistinctBy(c => c.Factor), 3);
        if (causes.Count == 0) causes.Add(new EventCause("Attackers called away", "No attacking formation was left to continue. They were destroyed, driven back or given other orders.", Fx.One));
        else foreach (int i in b.AllAttackers) w.Countries[w.Formations[i].Country].SetbackTick[b.Region] = w.Tick;
        causes.AddRange(CombatModel.ExplainBattle(w, b, attackerLost: true).Take(5 - causes.Count));
        var sent = b.AllAttackers.Select(i => w.Formations[i]).ToList();
        w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.AttackAbandoned, Importance = 2,
            Headline = $"{Names(w, sent)} {(CountriesOf(sent).Length == 1 ? "breaks" : "break")} off the attack on {w.Regions[b.Region].Name}",
            Countries = CountriesOf(involved.Select(i => w.Formations[i])), Regions = [b.Region], Formations = involved,
            Causes = causes, Changes = Losses(b), CausedBy = [b.StartEvent],
        });
    }

    private static int[] Involved(Battle b) => b.AllAttackers.Concat(b.AllDefenders).Distinct().ToArray();

    private static StateChange[] Losses(Battle b) =>
    [
        new("Attackers", "Personnel lost", "0", Fx.Number(b.AttackerLosses)),
        new("Defenders", "Personnel lost", "0", Fx.Number(b.DefenderLosses)),
    ];

    /// <summary>Each country once, attackers first because they are listed first.</summary>
    private static int[] CountriesOf(IEnumerable<Formation> formations) =>
        formations.Select(f => f.Country).Distinct().ToArray();

    private static string Names(World w, List<Formation> side)
    {
        string[] names = [.. CountriesOf(side).Select(c => w.Countries[c].Name)];
        return names.Length < 2 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }

    private static string Count(int n) => n == 1 ? "1 formation" : $"{n} formations";
    private static int Hours(int days) => days * 24 / Fx.One;
}
