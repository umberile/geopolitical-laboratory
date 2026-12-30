using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;

namespace GeoLab.Simulation.Model;

/// <summary>
/// Visits everything that can change while a world runs. Add new state here and it is hashed,
/// saved and restored at once. A test changes every settable property in turn to catch omissions.
/// </summary>
internal static class WorldState
{
    public static void Pass(World w, StateStream s)
    {
        int regions = w.Regions.Length, countries = w.Countries.Length, formations = w.Formations.Length;
        w.Seed = (ulong)s.Number((long)w.Seed);
        w.Tick = s.Number(w.Tick);
        w.NextBattleId = s.Int(w.NextBattleId);
        s.Runs(regions, r => w.LastControlEvent[r], (r, v) => w.LastControlEvent[r] = checked((int)v));
        s.Runs(regions, r => w.LastControlTick[r], (r, v) => w.LastControlTick[r] = v);
        Pass(w.AtWar, s, countries);
        Pass(w.Allied, s, countries);
        foreach (var r in w.Regions)
        {
            r.Controller = Held(s.Index(r.Controller, countries));
            r.Infrastructure = s.Int(r.Infrastructure);
            r.Fortification = s.Int(r.Fortification);
        }
        foreach (var c in w.Countries) Pass(c, s, regions);
        foreach (var h in w.Commands)
        {
            h.Boldness = s.Int(h.Boldness);
            h.Caution = s.Int(h.Caution);
        }
        foreach (var f in w.Formations) Pass(f, s, regions);

        int battles = s.Length(w.Ongoing.Count);
        if (s.Loading) w.Ongoing.Clear();
        for (int i = 0; i < battles; i++)
        {
            var old = s.Loading ? null : w.Ongoing[i];
            int id = s.Int(old?.Id ?? 0), region = Held(s.Index(old?.Region ?? 0, regions));
            long start = s.Number(old?.StartTick ?? 0);
            var battle = old ?? new Battle(Systems.CombatModel.FactorCount(w)) { Id = id, Region = region, StartTick = start };
            Pass(battle, s, formations, countries);
            if (s.Loading) w.Ongoing.Add(battle);
        }
    }

    private static void Pass(bool[,] relation, StateStream s, int n) =>
        s.Runs(n * n, i => relation[i / n, i % n] ? 1 : 0, (i, v) => relation[i / n, i % n] = v != 0);

    private static int Held(int index) => index >= 0 ? index : throw new InvalidDataException("The saved state is missing a required reference.");

    private static void Pass(Country c, StateStream s, int regions)
    {
        c.WarSupport = s.Int(c.WarSupport);
        c.CasualtyTolerance = s.Int(c.CasualtyTolerance);
        c.Aggression = s.Int(c.Aggression);
        c.AttackThreshold = s.Int(c.AttackThreshold);
        c.IntelligenceReliability = s.Int(c.IntelligenceReliability);
        c.AllianceCommitment = s.Int(c.AllianceCommitment);
        s.Each(c.Supplies);
        c.Manpower = s.Int(c.Manpower);
        s.Each(c.EquipmentStock);
        s.Each(c.EquipmentRemainder);
        c.Stance = s.Enum(c.Stance);
        c.StanceReason = s.Text(c.StanceReason);
        c.StanceEvent = s.Int(c.StanceEvent);
        c.ObjectiveEvent = s.Int(c.ObjectiveEvent);
        c.Objective = s.Index(c.Objective, regions);
        c.PerceivedRatio = s.Int(c.PerceivedRatio);
        s.Runs(c.EnemyEstimate);
        s.Runs(c.EstimateTick);
        s.Runs(c.SetbackTick);
        s.Runs(c.SupplyReach);
        c.Casualties = s.Number(c.Casualties);
        c.CasualtiesYesterday = s.Number(c.CasualtiesYesterday);
        c.CasualtiesAtLastReview = s.Number(c.CasualtiesAtLastReview);
    }

    private static void Pass(Formation f, StateStream s, int regions)
    {
        f.Location = Held(s.Index(f.Location, regions));
        f.NextRegion = s.Index(f.NextRegion, regions);
        f.ProgressMeters = s.Int(f.ProgressMeters);
        f.Order.Kind = s.Enum(f.Order.Kind);
        f.Order.Target = s.Index(f.Order.Target, regions);
        f.Order.IssuedTick = s.Number(f.Order.IssuedTick);
        f.Order.Reason = s.Text(f.Order.Reason);
        f.Order.EventId = s.Int(f.Order.EventId);
        f.Destroyed = s.Flag(f.Destroyed);
        f.InBattle = s.Flag(f.InBattle);
        f.Personnel = s.Int(f.Personnel);
        s.Each(f.Equipment);
        s.Each(f.Damaged);
        s.Each(f.LossRemainder);
        f.Organization = s.Int(f.Organization);
        f.Morale = s.Int(f.Morale);
        f.Fatigue = s.Int(f.Fatigue);
        f.Readiness = s.Int(f.Readiness);
        f.Training = s.Int(f.Training);
        f.Experience = s.Int(f.Experience);
        f.Maintenance = s.Int(f.Maintenance);
        f.Entrenchment = s.Int(f.Entrenchment);
        s.Each(f.Supplies);
        f.Supply = s.Enum(f.Supply);
        f.LastDelivery = s.Int(f.LastDelivery);
        f.Connected = s.Flag(f.Connected);
        f.SupplyConstraint = s.Text(f.SupplyConstraint);
    }

    private static void Pass(Battle b, StateStream s, int formations, int countries)
    {
        b.StartEvent = s.Int(b.StartEvent);
        b.Hours = s.Int(b.Hours);
        b.UnfavorableHours = s.Int(b.UnfavorableHours);
        b.Breakthrough = s.Flag(b.Breakthrough);
        b.Ratio = s.Int(b.Ratio);
        b.AttackPower = s.Number(b.AttackPower);
        b.DefensePower = s.Number(b.DefensePower);
        b.AttackerLosses = s.Int(b.AttackerLosses);
        b.DefenderLosses = s.Int(b.DefenderLosses);
        b.LastAttackerCountry = s.Index(b.LastAttackerCountry, countries);
        b.AttackFactors = s.Numbers(b.AttackFactors);
        b.DefenseFactors = s.Numbers(b.DefenseFactors);
        b.Attackers = s.Indices(b.Attackers, formations);
        b.Defenders = s.Indices(b.Defenders, formations);
        Refill(b.AllAttackers, s, formations);
        Refill(b.AllDefenders, s, formations);
        b.AttackPowerSum = s.Number(b.AttackPowerSum);
        b.DefensePowerSum = s.Number(b.DefensePowerSum);
        s.Each(b.AttackFactorSum);
        s.Each(b.DefenseFactorSum);
        Refill(b.OutcomeEvents, s, int.MaxValue);
        int quits = s.Length(b.AttackerQuits.Count);
        for (int i = 0; i < quits; i++)
        {
            var old = s.Loading ? null : b.AttackerQuits[i];
            var quit = new EventCause(s.Text(old?.Factor ?? ""), s.Text(old?.Detail ?? ""), s.Int(old?.Weight ?? 0));
            if (s.Loading) b.AttackerQuits.Add(quit);
        }
    }

    private static void Refill(List<int> list, StateStream s, int count)
    {
        var values = s.Indices(list, count);
        if (!s.Loading) return;
        list.Clear();
        list.AddRange(values);
    }
}
