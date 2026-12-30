using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Daily national production, scaled by the share of home industry still held, and the drift of
/// public support for a war. Trade, mobilization and unrest act on it through the state of the economy.
/// </summary>
internal static class EconomySystem
{
    /// <summary>Stocks stop growing here. Far beyond any real figure, and safely inside the number range.</summary>
    private const long StockLimit = 1_000_000_000;

    public static int IndustryShare(World w, Country c)
    {
        if (c.InitialIndustry == 0) return Fx.One;
        long held = 0;
        foreach (var r in w.Regions) if (r.Owner == c.Index && r.Controller == c.Index) held += Fx.Mul(r.Def.Industry, Fx.One - r.Devastation);
        return Math.Min(Fx.One, Fx.Ratio(held, c.InitialIndustry));
    }

    public static void Daily(World w)
    {
        foreach (var c in w.Countries)
        {
            int share = (int)Fx.Mul(IndustryShare(w, c), c.Economy);
            for (int i = 0; i < c.Supplies.Count; i++)
            {
                c.Supplies[i] = Math.Min(StockLimit * 1000, c.Supplies[i] + Fx.Mul(c.SupplyOutput[i] * 1000L, share));
            }
            c.Manpower = (int)Math.Min(StockLimit, c.Manpower + Fx.Mul(c.Def.ManpowerPerDay, share));
            for (int i = 0; i < c.EquipmentStock.Count; i++)
            {
                c.EquipmentRemainder[i] += (int)Fx.Mul(c.EquipmentOutput[i], share);
                c.EquipmentStock[i] = (int)Math.Min(StockLimit, (long)c.EquipmentStock[i] + c.EquipmentRemainder[i] / 100);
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
