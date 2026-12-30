using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>Rest, entrenchment, repair and replacements, plus the slow repair of regions.</summary>
internal static class RecoverySystem
{
    public static void Hourly(World w)
    {
        var rules = w.Rules;
        var peaceful = w.Countries.Select(c => w.HasPolitics && !w.IsAtWar(c.Index)).ToArray();
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            if (f.InBattle)
            {
                f.Readiness = Fx.Clamp(f.Readiness - rules.ReadinessCombat);
                f.Maintenance = Fx.Clamp(f.Maintenance - rules.MaintenanceCombat);
                continue;
            }
            if (f.NextRegion >= 0)
            {
                f.Readiness = Fx.Clamp(f.Readiness - rules.ReadinessMove);
                f.Maintenance = Fx.Clamp(f.Maintenance - rules.MaintenanceMove);
                f.Fatigue = Fx.Clamp(f.Fatigue + rules.FatigueMove);
                continue;
            }

            bool resting = f.Order.Kind == OrderKind.Rest;
            int supply = f.Supply switch
            {
                SupplyStatus.Full or SupplyStatus.Adequate => Fx.One,
                SupplyStatus.Strained => 6000,
                SupplyStatus.Critical => 1500,
                _ => 0,
            };
            f.Fatigue = Fx.Clamp(f.Fatigue - (resting ? rules.FatigueRest : rules.FatigueHold));
            f.Entrenchment = Math.Min(rules.MaxEntrenchment, f.Entrenchment + rules.EntrenchmentPerHour);

            // Tired or gutted formations cannot regain full cohesion until they rest and refill.
            int ceiling = Fx.Clamp(Math.Min(Fx.One - f.Fatigue / 4, 4000 + f.Manning * 6 / 10));
            if (f.Organization < ceiling)
            {
                f.Organization = Math.Min(ceiling, f.Organization + (int)Fx.Mul(resting ? rules.OrganizationRest : rules.OrganizationHold, supply));
            }
            if (supply == 0) f.Organization = Fx.Clamp(f.Organization - 15);

            int baseline = (f.Training + w.Countries[f.Country].WarSupport) / 2 - (supply < 6000 ? 2500 : 0);
            f.Morale = Fx.Clamp(f.Morale + Math.Sign(baseline - f.Morale) * Math.Min(8, Math.Abs(baseline - f.Morale)));
            // Without supplies, vehicles and weapons fall out of service faster than crews can restore them.
            if (supply < 6000) f.Readiness = Fx.Clamp(f.Readiness - rules.ReadinessRecovery);
            // In peace a formation is kept only as ready as its country can afford.
            else if (!peaceful[f.Country] || f.Readiness < PoliticsSystem.Ceiling(f, w.Countries[f.Country])) f.Readiness = Fx.Clamp(f.Readiness + rules.ReadinessRecovery);
            if (supply >= 6000 && f.Maintenance < f.Def.Maintenance)
            {
                f.Maintenance = Math.Min(f.Def.Maintenance, f.Maintenance + (resting ? rules.MaintenanceRest : rules.MaintenanceHold));
            }
        }

        foreach (var r in w.Regions)
        {
            if (r.Infrastructure < r.Def.Infrastructure && w.BattleIn(r.Index) is null)
            {
                r.Infrastructure = Math.Min(r.Def.Infrastructure, r.Infrastructure + rules.InfrastructureRepair);
            }
        }
    }

    /// <summary>Daily replacements and repairs for formations out of contact and in supply.</summary>
    public static void Daily(World w)
    {
        var waiting = w.Formations
            .Where(f => !f.Destroyed && !f.InBattle && f.NextRegion < 0 && f.Supply <= SupplyStatus.Strained)
            .OrderBy(f => f.Manning).ThenBy(f => f.Index);
        foreach (var f in waiting)
        {
            var country = w.Countries[f.Country];
            int people = Math.Min(Math.Min(f.Template.Personnel * 3 / 100, (w.HasPolitics ? f.Establishment(country.Mobilization) : f.Template.Personnel) - f.Personnel), country.Manpower);
            if (people > 0)
            {
                // Newcomers dilute hard-won experience.
                f.Experience = (int)((long)f.Experience * f.Personnel / (f.Personnel + people));
                f.Personnel += people;
                country.Manpower -= people;
            }
            var authorized = f.Type.Equipment;
            for (int i = 0; i < authorized.Count; i++)
            {
                int repaired = f.Damaged[i] == 0 ? 0 : Math.Max(1, (int)Fx.Mul(f.Damaged[i], 800 + f.Maintenance * 12 / 100));
                repaired = Math.Min(repaired, f.Damaged[i]);
                f.Damaged[i] -= repaired;
                f.Equipment[i] += repaired;
                int missing = authorized[i] - f.Equipment[i] - f.Damaged[i];
                int issued = Math.Clamp(Math.Min(missing, Math.Max(1, authorized[i] * 3 / 100)), 0, country.EquipmentStock[i]);
                f.Equipment[i] += issued;
                country.EquipmentStock[i] -= issued;
            }
        }
    }
}
