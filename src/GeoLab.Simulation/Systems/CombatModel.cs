using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Everything that scales a formation's fighting power up or down, apart from its supplies. Each
/// of the scenario's supplies has a factor of its own after these.
/// </summary>
public enum CombatFactor
{
    Organization, Morale, Fatigue, Readiness, Skill,
    Terrain, Fortification, Entrenchment, River, Distraction, Flanking, Coordination, Air,
}

/// <summary>
/// Pure functions that turn formation state into fighting power. Keeping every modifier in a
/// named slot is what lets the game explain a result instead of only reporting it.
/// </summary>
public static class CombatModel
{
    private const int Fixed = (int)CombatFactor.Air + 1, FirstOutside = (int)CombatFactor.Terrain;

    public static int FactorCount(World w) => Fixed + w.Scenario.Supplies.Count;
    public static string FactorName(World w, int factor) => factor < Fixed ? ((CombatFactor)factor).ToString() : w.Scenario.Supplies[factor - Fixed].Name;

    /// <summary>Material strength before any conditions are applied.</summary>
    public static long BasePower(World w, Formation f, bool attacking)
    {
        var kinds = w.Scenario.Equipment;
        long power = (long)f.Personnel * (attacking ? w.Rules.PersonnelAttack : w.Rules.PersonnelDefense) / 100;
        // Below half strength there are not enough crews for everything. This comes with mobilization, as part of politics.
        int crewed = w.HasPolitics ? Math.Min(Fx.One, f.Manning * 2) : Fx.One;
        for (int i = 0; i < kinds.Count; i++) power += Fx.Mul((long)f.Equipment[i] * (attacking ? kinds[i].Attack : kinds[i].Defense), crewed);
        return Fx.Mul(power, f.Template.Quality);
    }

    /// <summary>Modifiers from the formation's own condition.</summary>
    public static void ConditionFactors(World w, Formation f, bool attacking, int[] factors)
    {
        Array.Fill(factors, Fx.One);
        factors[(int)CombatFactor.Organization] = Fx.Lerp(3000, 10_000, f.Organization);
        factors[(int)CombatFactor.Morale] = Fx.Lerp(6000, 11_000, f.Morale);
        factors[(int)CombatFactor.Fatigue] = Fx.Lerp(10_000, 6000, f.Fatigue);
        factors[(int)CombatFactor.Readiness] = Fx.Lerp(5000, 10_000, f.Readiness);
        factors[(int)CombatFactor.Skill] = Fx.Lerp(7500, 13_000, Math.Min(Fx.One, f.Training * 6 / 10 + f.Experience * 4 / 10));
        for (int i = 0; i < w.Scenario.Supplies.Count; i++)
        {
            var s = w.Scenario.Supplies[i];
            factors[Fixed + i] = Fx.Lerp(attacking ? s.AttackWithout : s.DefenseWithout, 10_000, Math.Min(Fx.One, Fx.Ratio(f.SupplyDays(i), s.EnoughDays)));
        }
    }

    public static long Apply(long power, int[] factors)
    {
        // The formation's own condition, then its supplies, then its surroundings. Rounding makes the order part of the result.
        for (int i = 0; i < FirstOutside; i++) power = Fx.Mul(power, factors[i]);
        for (int i = Fixed; i < factors.Length; i++) power = Fx.Mul(power, factors[i]);
        for (int i = FirstOutside; i < Fixed; i++) power = Fx.Mul(power, factors[i]);
        return power;
    }

    /// <summary>Power a command credits its own formation with, before terrain.</summary>
    public static long PlanningPower(World w, Formation f, bool attacking)
    {
        var factors = new int[FactorCount(w)];
        ConditionFactors(w, f, attacking, factors);
        return Apply(BasePower(w, f, attacking), factors);
    }

    public static long AttackPower(World w, Formation f, int target, int[] factors)
    {
        ConditionFactors(w, f, attacking: true, factors);
        var connection = w.ConnectionBetween(f.Location, target);
        if (connection is { Def.River: true }) factors[(int)CombatFactor.River] = w.Rules.RiverPenalty;
        if (w.BattleIn(f.Location) is not null) factors[(int)CombatFactor.Distraction] = 7000;
        return Apply(BasePower(w, f, attacking: true), factors);
    }

    public static long DefensePower(World w, Formation f, int[] factors)
    {
        ConditionFactors(w, f, attacking: false, factors);
        var region = w.Regions[f.Location];
        factors[(int)CombatFactor.Terrain] = w.Rules.TerrainDefense[(int)region.Def.Terrain];
        factors[(int)CombatFactor.Fortification] = Fx.One + region.Fortification;
        factors[(int)CombatFactor.Entrenchment] = Fx.One + f.Entrenchment;
        if (f.Order.Kind == OrderKind.Attack) factors[(int)CombatFactor.Distraction] = 7000;
        return Apply(BasePower(w, f, attacking: false), factors);
    }

    /// <summary>
    /// How well a side works together. Commands under the same superior are used to each other. Others,
    /// such as the armies of different allies, have to improvise. Formations directly under a headquarters
    /// belong with the commands below it.
    /// </summary>
    public static int Coordination(World w, IEnumerable<Formation> side)
    {
        var all = side.ToList();
        var above = all.Select(f => f.Command < 0 ? -1 : w.Commands[f.Command].Superior).ToHashSet();
        int separate = all.Select(f => f.Command < 0 ? -1 - f.Country : above.Contains(f.Command) || w.Commands[f.Command].Superior < 0 ? f.Command : w.Commands[f.Command].Superior).Distinct().Count();
        return Fx.One - Math.Clamp(separate - 1, 0, 3) * w.Rules.DividedCommandPenalty;
    }

    /// <summary>Explains why one formation gave way, from the conditions in that hour.</summary>
    public static List<EventCause> ExplainHour(World w, Battle b) =>
        Explain(w, b.AttackPower, b.DefensePower, b.DefenseFactors, b.AttackFactors, attackerLost: false, "In that hour");

    /// <summary>
    /// Explains how a battle ended, from its average over every hour. The last hour alone would
    /// mostly describe the collapse, not what led to it.
    /// </summary>
    public static List<EventCause> ExplainBattle(World w, Battle b, bool attackerLost)
    {
        int[] attack = [.. b.AttackFactorSum.Select(s => (int)(s / b.Hours))];
        int[] defense = [.. b.DefenseFactorSum.Select(s => (int)(s / b.Hours))];
        return attackerLost
            ? Explain(w, b.DefensePowerSum, b.AttackPowerSum, attack, defense, attackerLost, "Over the battle")
            : Explain(w, b.AttackPowerSum, b.DefensePowerSum, defense, attack, attackerLost, "Over the battle");
    }

    private static List<EventCause> Explain(World w, long enemyPower, long ownPower, IReadOnlyList<int> own, IReadOnlyList<int> enemy, bool attackerLost, string when)
    {
        var (loser, winner) = attackerLost ? ("attackers", "defenders") : ("defenders", "attackers");
        var causes = new List<EventCause>();
        int against = Fx.Ratio(enemyPower, ownPower);
        if (against > 11_000)
        {
            causes.Add(new EventCause("Overmatched", $"{when} the {winner} had {Fx.Times(against)} times the effective power of the {loser}.", Math.Min(against - Fx.One, 20_000)));
        }
        for (int i = 0; i < own.Count; i++)
        {
            if (own[i] < 9200) causes.Add(new EventCause(Weakness(w, i), $"Cut the {loser}' power to {Fx.Percent(own[i])}.", Fx.One - own[i]));
            if (enemy[i] > 10_800) causes.Add(new EventCause(Advantage(w, i), $"Raised the {winner}' power to {Fx.Percent(enemy[i])}.", enemy[i] - Fx.One));
        }
        return Strongest(causes, 4);
    }

    public static List<EventCause> Strongest(IEnumerable<EventCause> causes, int count) =>
        causes.OrderByDescending(c => c.Weight).ThenBy(c => c.Factor, StringComparer.Ordinal).Take(count).ToList();

    private static string Weakness(World w, int factor) => factor >= Fixed ? $"{FactorName(w, factor)} shortage" : (CombatFactor)factor switch
    {
        CombatFactor.Organization => "Low organization",
        CombatFactor.Morale => "Low morale",
        CombatFactor.Fatigue => "Fatigue",
        CombatFactor.Readiness => "Low readiness",
        CombatFactor.Skill => "Limited training",
        CombatFactor.River => "River crossing",
        CombatFactor.Distraction => "Fighting on two fronts",
        CombatFactor.Coordination => "Divided command",
        var f => f.ToString(),
    };

    private static string Advantage(World w, int factor) => (CombatFactor)factor switch
    {
        CombatFactor.Skill => "Skilled opponent",
        CombatFactor.Terrain => "Defensive terrain",
        CombatFactor.Fortification => "Fortifications",
        CombatFactor.Entrenchment => "Entrenched enemy",
        CombatFactor.Flanking => "Attacked from several sides",
        CombatFactor.Morale => "High enemy morale",
        CombatFactor.Air => "Enemy air support",
        _ => $"Enemy {FactorName(w, factor).ToLowerInvariant()}",
    };
}
