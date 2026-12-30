using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Maintains each country's picture of the enemy. Commands plan only from these estimates.
/// Contact gives a noisy count of what is there; deep areas are seen rarely and otherwise go stale.
/// Organization, supply and morale are never visible.
/// </summary>
internal static class IntelligenceSystem
{
    public static void Step(World w)
    {
        long day = w.Tick / 24;
        var present = w.Formations.Where(f => !f.Destroyed).ToLookup(f => f.Location);
        foreach (var c in w.Countries)
        {
            if (!w.IsAtWar(c.Index))
            {
                c.EnemyEstimate.Fill(0);
                c.EstimateTick.Fill(-1);
                continue;
            }
            for (int r = 0; r < w.Regions.Length; r++)
            {
                if (!w.Hostile(c.Index, w.Regions[r].Controller))
                {
                    c.EnemyEstimate[r] = 0;
                    c.EstimateTick[r] = -1;
                    continue;
                }
                bool contact = InContact(w, c.Index, r);
                // A region that has only now become hostile was visible until a moment ago.
                bool glimpsed = c.EstimateTick[r] < 0 || (w.Tick % 24 == 0 &&
                    w.Random.Range(RandomStream.DeepReconnaissance, day, c.Index, r, 0, Fx.One - 1) < c.IntelligenceReliability / 2);
                if (!contact && !glimpsed) continue;

                long actual = 0;
                foreach (var f in present[r])
                {
                    if (w.Hostile(c.Index, f.Country)) actual += CombatModel.BasePower(w, f, attacking: false);
                }
                int spread = (Fx.One - c.IntelligenceReliability) * (contact ? 5 : 9) / 10;
                int error = w.Random.Range(RandomStream.IntelNoise, day, c.Index, r, -spread, spread);
                c.EnemyEstimate[r] = Fx.Mul(actual, Fx.One + error);
                c.EstimateTick[r] = w.Tick;
            }
        }
    }

    private static bool InContact(World w, int country, int region)
    {
        foreach (var link in w.Regions[region].Links)
        {
            if (w.Friendly(country, w.Regions[link.Region].Controller)) return true;
        }
        return false;
    }
}
