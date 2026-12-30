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
        for (int a = 0; a < w.Scenario.Alliances.Count; a++) for (int c = 0; c < countries; c++) w.Member[a, c] = s.Flag(w.Member[a, c]);
        for (int t = 0; t < w.TreatyInForce.Length; t++) w.TreatyInForce[t] = s.Flag(w.TreatyInForce[t]);
        Pass(w.Guests, s, countries);
        Pass(w.Sanctioning, s, countries);
        Pass(w.Opinions, s, countries);
        Pass(w.Tensions, s, countries);
        Pass(w.TensionEvent, s, countries);
        s.Runs(countries * countries, i => w.TruceUntil[i / countries, i % countries], (i, v) => w.TruceUntil[i / countries, i % countries] = v);
        foreach (var r in w.Regions)
        {
            r.Controller = Held(s.Index(r.Controller, countries));
            r.Infrastructure = s.Int(r.Infrastructure);
            r.Fortification = s.Int(r.Fortification);
            r.Devastation = s.Int(r.Devastation);
        }
        foreach (var c in w.Countries) Pass(c, s, regions);
        foreach (var h in w.Commands)
        {
            h.Boldness = s.Int(h.Boldness);
            h.Caution = s.Int(h.Caution);
        }
        foreach (var f in w.Formations) Pass(f, s, regions);
        foreach (var a in w.Wings) Pass(a, s, regions);

        int wars = s.Length(w.OpenWars.Count);
        if (s.Loading) w.OpenWars.Clear();
        for (int i = 0; i < wars; i++)
        {
            var old = s.Loading ? null : w.OpenWars[i];
            int attacker = Held(s.Index(old?.Attacker ?? 0, countries)), defender = Held(s.Index(old?.Defender ?? 0, countries));
            long begun = s.Number(old?.StartTick ?? 0);
            var war = old ?? new War { Attacker = attacker, Defender = defender, StartTick = begun };
            war.StartEvent = s.Int(war.StartEvent);
            Refill(war.AttackerSide, s, countries);
            Refill(war.DefenderSide, s, countries);
            if (s.Loading) w.OpenWars.Add(war);
        }

        int crises = s.Length(w.OpenCrises.Count);
        if (s.Loading) w.OpenCrises.Clear();
        for (int i = 0; i < crises; i++)
        {
            var old = s.Loading ? null : w.OpenCrises[i];
            int a = Held(s.Index(old?.A ?? 0, countries)), b = Held(s.Index(old?.B ?? 0, countries));
            long since = s.Number(old?.StartTick ?? 0);
            var crisis = old ?? new Crisis { A = a, B = b, StartTick = since };
            crisis.StartEvent = s.Int(crisis.StartEvent);
            crisis.LastEvent = s.Int(crisis.LastEvent);
            crisis.PostureA = s.Enum(crisis.PostureA);
            crisis.PostureB = s.Enum(crisis.PostureB);
            if (s.Loading) w.OpenCrises.Add(crisis);
        }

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

    private static void Pass(int[,] relation, StateStream s, int n) =>
        s.Runs(n * n, i => relation[i / n, i % n], (i, v) => relation[i / n, i % n] = checked((int)v));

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
        c.Stability = s.Int(c.Stability);
        c.Economy = s.Int(c.Economy);
        c.Mobilization = s.Int(c.Mobilization);
        c.MobilizationGoal = s.Enum(c.MobilizationGoal);
        c.Unrest = s.Flag(c.Unrest);
        c.GovernmentSince = s.Number(c.GovernmentSince);
        c.NuclearStep = s.Enum(c.NuclearStep);
        c.NuclearTick = s.Number(c.NuclearTick);
        c.NuclearEvent = s.Int(c.NuclearEvent);
        c.BattlefieldWeapons = s.Int(c.BattlefieldWeapons);
        c.StrategicWeapons = s.Int(c.StrategicWeapons);
        c.HomelandDevastation = s.Int(c.HomelandDevastation);
        c.CivilianDeaths = s.Number(c.CivilianDeaths);
        c.AircraftStock = s.Int(c.AircraftStock);
        c.AircraftRemainder = s.Int(c.AircraftRemainder);
        c.AircraftLost = s.Number(c.AircraftLost);
        c.AirControl = s.Int(c.AirControl);
        c.AirState = s.Enum(c.AirState);
        c.Casualties = s.Number(c.Casualties);
        c.CasualtiesYesterday = s.Number(c.CasualtiesYesterday);
        c.CasualtiesAtLastReview = s.Number(c.CasualtiesAtLastReview);
        c.CasualtiesBeforeWar = s.Number(c.CasualtiesBeforeWar);
    }

    private static void Pass(AirWing a, StateStream s, int regions)
    {
        a.Base = Held(s.Index(a.Base, regions));
        a.Aircraft = s.Int(a.Aircraft);
        a.LossRemainder = s.Int(a.LossRemainder);
        a.Readiness = s.Int(a.Readiness);
        a.Mission = s.Enum(a.Mission);
        a.Target = s.Index(a.Target, regions);
        a.Destroyed = s.Flag(a.Destroyed);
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
        f.CalledUp = s.Int(f.CalledUp);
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
        b.AttackSupport = s.Number(b.AttackSupport);
        b.DefenseSupport = s.Number(b.DefenseSupport);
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
