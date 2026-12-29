using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Daily national production, scaled by the share of home industry still held, and the drift of
/// public support for a war. A deliberate simplification until the economy milestone.
/// </summary>
internal static class EconomySystem
{
    public static int IndustryShare(World w, Country c)
    {
        if (c.InitialIndustry == 0) return Fx.One;
        long held = 0;
        foreach (var r in w.Regions) if (r.Owner == c.Index && r.Controller == c.Index) held += r.Def.Industry;
        return Math.Min(Fx.One, Fx.Ratio(held, c.InitialIndustry));
    }

    public static void Daily(World w)
    {
        foreach (var c in w.Countries)
        {
            int share = IndustryShare(w, c);
            c.Fuel += Fx.Mul(c.Def.FuelPerDay * 1000, share);
            c.Ammo += Fx.Mul(c.Def.AmmoPerDay * 1000, share);
            c.Manpower += (int)Fx.Mul(c.Def.ManpowerPerDay, share);
            int[] output = c.Def.EquipmentPer100Days.ToArray();
            for (int i = 0; i < 3; i++)
            {
                c.EquipmentRemainder[i] += (int)Fx.Mul(output[i], share);
                c.EquipmentStock[i] += c.EquipmentRemainder[i] / 100;
                c.EquipmentRemainder[i] %= 100;
            }

            c.CasualtiesYesterday = c.Casualties - c.CasualtiesAtLastReview;
            c.CasualtiesAtLastReview = c.Casualties;
            if (w.IsAtWar(c.Index) && c.InitialPersonnel > 0)
            {
                // Losing 1% of the starting army in a day costs up to 1.5 points of support.
                long share100 = c.CasualtiesYesterday * Fx.One / c.InitialPersonnel;
                c.WarSupport = Fx.Clamp(c.WarSupport - Fx.Mul(share100 * 3 / 2, Fx.One - c.CasualtyTolerance));
            }
        }
    }
}
