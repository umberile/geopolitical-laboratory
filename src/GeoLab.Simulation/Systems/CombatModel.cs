using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>Everything that scales a formation's fighting power up or down.</summary>
public enum CombatFactor
{
    Organization, Morale, Fatigue, Readiness, Skill, Ammunition, Fuel,
    Terrain, Fortification, Entrenchment, River, Distraction, Flanking,
}

/// <summary>
/// Pure functions that turn formation state into fighting power. Keeping every modifier in a
/// named slot is what lets the game explain a result instead of only reporting it.
/// </summary>
public static class CombatModel
{
    public static readonly int FactorCount = Enum.GetValues<CombatFactor>().Length;

    /// <summary>Material strength before any conditions are applied.</summary>
    public static long BasePower(World w, Formation f, bool attacking)
    {
        int[] weights = attacking ? w.Rules.EquipmentAttack : w.Rules.EquipmentDefense;
        long power = (long)f.Personnel * (attacking ? w.Rules.PersonnelAttack : w.Rules.PersonnelDefense) / 100;
        for (int i = 0; i < 3; i++) power += (long)f.Equipment[i] * weights[i];
        return Fx.Mul(power, f.Template.Quality);
    }

    /// <summary>Modifiers from the formation's own condition.</summary>
    public static void ConditionFactors(Formation f, bool attacking, int[] factors)
    {
        Array.Fill(factors, Fx.One);
        factors[(int)CombatFactor.Organization] = Fx.Lerp(3000, 10_000, f.Organization);
        factors[(int)CombatFactor.Morale] = Fx.Lerp(6000, 11_000, f.Morale);
        factors[(int)CombatFactor.Fatigue] = Fx.Lerp(10_000, 6000, f.Fatigue);
        factors[(int)CombatFactor.Readiness] = Fx.Lerp(5000, 10_000, f.Readiness);
        factors[(int)CombatFactor.Skill] = Fx.Lerp(7500, 13_000, Math.Min(Fx.One, f.Training * 6 / 10 + f.Experience * 4 / 10));
        factors[(int)CombatFactor.Ammunition] = Fx.Lerp(2000, 10_000, Math.Min(Fx.One, f.AmmoDays));
        // Attackers need fuel to manoeuvre. Defenders suffer less from an empty tank.
        factors[(int)CombatFactor.Fuel] = Fx.Lerp(attacking ? 3500 : 7500, 10_000, Math.Min(Fx.One, f.FuelDays * 2));
    }

    public static long Apply(long power, int[] factors)
    {
        foreach (int factor in factors) power = Fx.Mul(power, factor);
        return power;
    }

    /// <summary>Power a command credits its own formation with, before terrain.</summary>
    public static long PlanningPower(World w, Formation f, bool attacking)
    {
        var factors = new int[FactorCount];
        ConditionFactors(f, attacking, factors);
        return Apply(BasePower(w, f, attacking), factors);
    }

    public static long AttackPower(World w, Formation f, int target, int[] factors)
    {
        ConditionFactors(f, attacking: true, factors);
        var connection = w.ConnectionBetween(f.Location, target);
        if (connection is { Def.River: true }) factors[(int)CombatFactor.River] = w.Rules.RiverPenalty;
        if (w.BattleIn(f.Location) is not null) factors[(int)CombatFactor.Distraction] = 7000;
        return Apply(BasePower(w, f, attacking: true), factors);
    }

    public static long DefensePower(World w, Formation f, int[] factors)
    {
        ConditionFactors(f, attacking: false, factors);
        var region = w.Regions[f.Location];
        factors[(int)CombatFactor.Terrain] = w.Rules.TerrainDefense[(int)region.Def.Terrain];
        factors[(int)CombatFactor.Fortification] = Fx.One + region.Fortification;
        factors[(int)CombatFactor.Entrenchment] = Fx.One + f.Entrenchment;
        if (f.Order.Kind == OrderKind.Attack) factors[(int)CombatFactor.Distraction] = 7000;
        return Apply(BasePower(w, f, attacking: false), factors);
    }

    /// <summary>Explains why one formation gave way, from the conditions in that hour.</summary>
    public static List<EventCause> ExplainHour(Battle b) =>
        Explain(b.AttackPower, b.DefensePower, b.DefenseFactors, b.AttackFactors, attackerLost: false, "In that hour");

    /// <summary>
    /// Explains how a battle ended, from its average over every hour. The last hour alone would
    /// mostly describe the collapse, not what led to it.
    /// </summary>
    public static List<EventCause> ExplainBattle(Battle b, bool attackerLost)
    {
        int[] attack = [.. b.AttackFactorSum.Select(s => (int)(s / b.Hours))];
        int[] defense = [.. b.DefenseFactorSum.Select(s => (int)(s / b.Hours))];
        return attackerLost
            ? Explain(b.DefensePowerSum, b.AttackPowerSum, attack, defense, attackerLost, "Over the battle")
            : Explain(b.AttackPowerSum, b.DefensePowerSum, defense, attack, attackerLost, "Over the battle");
    }

    private static List<EventCause> Explain(long enemyPower, long ownPower, IReadOnlyList<int> own, IReadOnlyList<int> enemy, bool attackerLost, string when)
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
            if (own[i] < 9200) causes.Add(new EventCause(Weakness((CombatFactor)i), $"Cut the {loser}' power to {Fx.Percent(own[i])}.", Fx.One - own[i]));
            if (enemy[i] > 10_800) causes.Add(new EventCause(Advantage((CombatFactor)i), $"Raised the {winner}' power to {Fx.Percent(enemy[i])}.", enemy[i] - Fx.One));
        }
        return Strongest(causes, 4);
    }

    public static List<EventCause> Strongest(IEnumerable<EventCause> causes, int count) =>
        causes.OrderByDescending(c => c.Weight).ThenBy(c => c.Factor, StringComparer.Ordinal).Take(count).ToList();

    private static string Weakness(CombatFactor f) => f switch
    {
        CombatFactor.Organization => "Low organization",
        CombatFactor.Morale => "Low morale",
        CombatFactor.Fatigue => "Fatigue",
        CombatFactor.Readiness => "Low readiness",
        CombatFactor.Skill => "Limited training",
        CombatFactor.Ammunition => "Ammunition shortage",
        CombatFactor.Fuel => "Fuel shortage",
        CombatFactor.River => "River crossing",
        CombatFactor.Distraction => "Fighting on two fronts",
        _ => f.ToString(),
    };

    private static string Advantage(CombatFactor f) => f switch
    {
        CombatFactor.Skill => "Skilled opponent",
        CombatFactor.Terrain => "Defensive terrain",
        CombatFactor.Fortification => "Fortifications",
        CombatFactor.Entrenchment => "Entrenched enemy",
        CombatFactor.Flanking => "Attacked from several sides",
        CombatFactor.Morale => "High enemy morale",
        _ => $"Enemy {f.ToString().ToLowerInvariant()}",
    };
}
