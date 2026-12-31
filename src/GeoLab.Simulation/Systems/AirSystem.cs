using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// Air power, simplified to one round of missions every six hours. Every wing chooses its own
/// mission from its base: control of the air, support for a battle, attacks on roads and troops
/// behind the front, or attacks on enemy bases. Who controls the air decides how well that works.
/// </summary>
internal static class AirSystem
{
    public const int Interval = 6;

    public static void Step(World w)
    {
        foreach (var b in w.Ongoing) b.AttackSupport = b.DefenseSupport = 0;
        if (w.Wings.IsEmpty) return;
        foreach (var a in w.Wings) if (!a.Destroyed && !w.CanEnterFreely(a.Country, a.Base)) Evacuate(w, a);

        int n = w.Countries.Length;
        var fighting = w.Countries.Select(c => w.IsAtWar(c.Index)).ToArray();
        foreach (var a in w.Wings)
        {
            if (a.Destroyed || fighting[a.Country]) continue;
            (a.Mission, a.Target) = (AirMission.None, -1);
            a.Readiness = Math.Min(Math.Max(a.Readiness, a.Def.Readiness), a.Readiness + 25);
        }
        // Control of the air is about one war. The next begins with nobody in charge.
        foreach (var c in w.Countries) if (!fighting[c.Index]) (c.AirControl, c.AirState) = (5000, AirState.Contested);
        if (w.Tick % 24 < Interval) Replace(w);
        if (!fighting.Contains(true)) return;
        var reaches = Reaches(w, fighting);
        var cover = Cover(w, fighting, reaches);
        // Each side's strength over a region, as every country at war counts it.
        var own = new long[n][];
        var foe = new long[n][];
        for (int c = 0; c < n; c++)
        {
            own[c] = new long[w.Regions.Length];
            foe[c] = new long[w.Regions.Length];
            if (!fighting[c]) continue;
            for (int o = 0; o < n; o++)
            {
                bool ours = w.FightsBeside(c, o);
                if (!fighting[o] || !ours && !w.AtWar[c, o]) continue;
                var into = ours ? own[c] : foe[c];
                for (int r = 0; r < into.Length; r++) into[r] += cover[o][r];
            }
        }
        int Control(int c, int r) => own[c][r] + foe[c][r] == 0 ? 5000 : Fx.Ratio(own[c][r], own[c][r] + foe[c][r]);
        int Threat(int c, int r) => foe[c][r] == 0 ? 0 : Fx.One - Control(c, r);

        foreach (var c in w.Countries) if (fighting[c.Index]) Review(w, c, r => Control(c.Index, r), own[c.Index].Any(x => x > 0) || foe[c.Index].Any(x => x > 0));
        var forces = w.Formations.Where(f => !f.Destroyed).ToLookup(f => f.Location);
        var bases = w.Wings.Where(a => !a.Destroyed).ToLookup(a => a.Base);
        // Patrols fly over the front, or over their own base if the country has none.
        var patrols = w.Countries.Select(c => !fighting[c.Index] ? [] : w.Regions.Where(r => w.CanEnterFreely(c.Index, r.Index) && w.IsFrontFor(r.Index, c.Index)).Select(r => r.Index).ToArray()).ToArray();
        foreach (var a in w.Wings)
        {
            if (!a.Destroyed && fighting[a.Country]) Fly(w, a, r => Control(a.Country, r), r => Threat(a.Country, r), patrols[a.Country], reaches[a.Index], forces, bases);
        }
    }

    // ---- Control of the air -----------------------------------------------------------------

    /// <summary>Fighter strength of each country over each region. It fades with distance from the base.</summary>
    private static long[][] Cover(World w, bool[] fighting, int[][] reaches)
    {
        var cover = w.Countries.Select(_ => new long[w.Regions.Length]).ToArray();
        foreach (var a in w.Wings)
        {
            if (a.Destroyed || !fighting[a.Country]) continue;
            long strength = Fx.Mul((long)a.Ready * a.Type.AirCombat, a.Skill);
            // Aircraft busy with ground targets only defend themselves.
            if (a.Mission is not (AirMission.Patrol or AirMission.None)) strength /= 3;
            for (int r = 0; r < w.Regions.Length; r++) cover[a.Country][r] += Fx.Mul(strength, reaches[a.Index][r]);
        }
        return cover;
    }

    /// <summary>What each wing can bring to each region. Wings of the same type at the same base share the answer.</summary>
    private static int[][] Reaches(World w, bool[] fighting)
    {
        var known = new Dictionary<(int Base, int Range), int[]>();
        return [.. w.Wings.Select(a =>
        {
            if (a.Destroyed || !fighting[a.Country]) return [];
            if (!known.TryGetValue((a.Base, a.Type.RangeKm), out int[]? reach))
            {
                known[(a.Base, a.Type.RangeKm)] = reach = [.. Enumerable.Range(0, w.Regions.Length).Select(r => Reach(w, a, r))];
            }
            return reach;
        })];
    }

    /// <summary>Full effect at the base, half at the end of its range, none beyond.</summary>
    private static int Reach(World w, AirWing a, int region)
    {
        int[] from = w.Regions[a.Base].Def.Center, to = w.Regions[region].Def.Center;
        long dx = to[0] - from[0], dy = to[1] - from[1], range = a.Type.RangeKm * 10L, distance = Fx.Sqrt(dx * dx + dy * dy);
        return distance > range ? 0 : Fx.One - (int)(distance * 5000 / range);
    }

    private static void Review(World w, Country c, Func<int, int> control, bool anyone)
    {
        long sum = 0;
        int count = 0;
        foreach (var r in w.Regions)
        {
            if (!w.CanEnterFreely(c.Index, r.Index) || !w.IsFrontFor(r.Index, c.Index)) continue;
            sum += control(r.Index);
            count++;
        }
        if (count == 0 || !anyone) return;
        int now = (int)(sum / count);
        c.AirControl = (c.AirControl * 3 + now) / 4;
        var state = c.AirState switch
        {
            AirState.Superior when c.AirControl > 6000 => AirState.Superior,
            AirState.Inferior when c.AirControl < 4000 => AirState.Inferior,
            _ => c.AirControl >= 6700 ? AirState.Superior : c.AirControl <= 3300 ? AirState.Inferior : AirState.Contested,
        };
        if (state == c.AirState) return;
        var before = c.AirState;
        c.AirState = state;
        // Allies share a front in the air. What the leading country of each side reports is news, the rest is detail.
        bool leads = w.OpenWars.Exists(k => k.Attacker == c.Index || k.Defender == c.Index);
        PoliticsSystem.Tell(w, EventKind.AirControl, leads ? 2 : 1, state switch { AirState.Superior => $"{c.Name} has control of the air over the front", AirState.Inferior => $"{c.Name} loses control of the air over the front", _ => $"The air over the front of {c.Name} is contested again" }, [c.Index],
            [new("Air power", $"Its side had {Fx.Percent(now)} of the fighter strength over its front. {Fx.Number(c.AircraftLost)} of its own aircraft had been lost.", Fx.One)], [new(c.Name, "Control of the air", before.ToString(), state.ToString())]);
    }

    // ---- Missions ---------------------------------------------------------------------------

    private static void Fly(World w, AirWing a, Func<int, int> control, Func<int, int> threat, int[] front, int[] reaches, ILookup<int, Formation> forces, ILookup<int, AirWing> bases)
    {
        var c = w.Countries[a.Country];
        int ready = a.Ready;
        if (ready < 3 || a.Readiness < 3000)
        {
            (a.Mission, a.Target) = (AirMission.None, -1);
            a.Readiness = Fx.Clamp(a.Readiness + 300);
            return;
        }
        // A wing that can do both flies for control of the air until that is no longer in doubt.
        bool patrol = a.Type.GroundAttack == 0 || a.Type.AirCombat >= a.Type.GroundAttack && c.AirControl < 5500 || a.Type.AirCombat > a.Type.GroundAttack * 2;
        int target = -1;
        long best = 0;
        var mission = AirMission.Patrol;
        for (int r = 0; r < w.Regions.Length && !patrol; r++)
        {
            int reach = reaches[r];
            // A battle can outlast its last defender by a few hours, so it counts even where nobody stands.
            if (reach == 0 || !forces.Contains(r) && !bases.Contains(r) && w.BattleIn(r) is null) continue;
            int odds = Fx.Lerp(3000, Fx.One, control(r));
            void Offer(AirMission kind, long value)
            {
                long score = Fx.Mul(Fx.Mul(value, reach), odds);
                if (score > best) (best, target, mission) = (score, r, kind);
            }
            if (w.BattleIn(r) is { } b && (Helps(w, a, b.Attackers, b.Defenders) || Helps(w, a, b.Defenders, b.Attackers)))
            {
                long already = Helps(w, a, b.Attackers, b.Defenders) ? b.AttackSupport : b.DefenseSupport;
                bool mine = b.Attackers.Concat(b.Defenders).Any(i => w.Formations[i].Country == a.Country);
                Offer(AirMission.Support, (mine ? 12_000 : 10_000) * 10_000L / (10_000 + already));
            }
            if (!w.AtWar[a.Country, w.Regions[r].Controller]) continue;
            int parked = bases[r].Where(o => w.AtWar[a.Country, o.Country]).Sum(o => o.Aircraft);
            if (parked > 0) Offer(AirMission.BaseStrike, 5000L * Math.Min(parked, 120) / 60);
            int troops = forces[r].Count(f => w.AtWar[a.Country, f.Country]);
            if (troops > 0) Offer(AirMission.Interdiction, 4000 + Math.Min(troops, 4) * 700 - (w.Regions[r].Infrastructure < 3000 ? 2000 : 0));
        }
        a.Mission = mission;
        a.Target = target;

        int facing = target >= 0 ? threat(target) : front.Length == 0 ? threat(a.Base) : (int)(front.Sum(r => (long)threat(r)) / front.Length);
        int danger = (int)Fx.Mul(w.Rules.AirCombatLoss, facing);
        if (target >= 0)
        {
            long weight = Fx.Mul(Fx.Mul(Fx.Mul((long)ready * a.Type.GroundAttack, a.Skill), reaches[target]), Fx.Lerp(3000, Fx.One, control(target)));
            danger += w.Rules.AirAttackLoss + Math.Min(200, forces[target].Where(f => w.AtWar[a.Country, f.Country]).Sum(f => (int)Fx.Mul(f.Template.AirDefense, f.Organization))) / 10;
            Attack(w, a, weight, forces, bases);
        }
        a.Readiness = Fx.Clamp(a.Readiness - 70 + (a.Readiness < 6000 ? 60 : 30));
        danger = (int)Fx.Mul(danger, w.Random.Range(RandomStream.AirLuck, w.Tick, a.Index, 0, 5000, 15_000));
        Lose(w, a, danger, [new("Losses in the air", $"The enemy had {Fx.Percent(facing)} of the fighter strength where it flew.", Fx.One)], -1);
    }

    /// <summary>True if one side of a battle has friends of the wing and the other an enemy of it.</summary>
    private static bool Helps(World w, AirWing a, IReadOnlyList<int> side, IReadOnlyList<int> other) =>
        side.Any(i => w.FightsBeside(a.Country, w.Formations[i].Country)) && other.Any(i => w.AtWar[a.Country, w.Formations[i].Country]);

    private static void Attack(World w, AirWing a, long weight, ILookup<int, Formation> forces, ILookup<int, AirWing> bases)
    {
        var region = w.Regions[a.Target];
        switch (a.Mission)
        {
            case AirMission.Support:
                var b = w.BattleIn(a.Target)!;
                if (Helps(w, a, b.Attackers, b.Defenders)) b.AttackSupport += weight;
                else b.DefenseSupport += weight;
                break;
            case AirMission.Interdiction:
                region.Infrastructure = Math.Max(Math.Min(region.Infrastructure, 2000), region.Infrastructure - (int)(weight / 40));
                foreach (var f in forces[a.Target]) if (w.AtWar[a.Country, f.Country]) f.Organization = Fx.Clamp(f.Organization - weight / 40, Math.Min(f.Organization, 4000));
                break;
            case AirMission.BaseStrike:
                var parked = bases[a.Target].Where(o => !o.Destroyed && w.AtWar[a.Country, o.Country]).ToList();
                int all = Math.Max(1, parked.Sum(o => o.Aircraft));
                foreach (var o in parked)
                {
                    // Shelters protect most aircraft. A strike closes runways more than it destroys what stands beside them.
                    o.Readiness = Fx.Clamp(o.Readiness - weight / 12);
                    Lose(w, o, (int)Math.Min(200, weight / all), [new("Base attacked", $"{a.Name} struck its base in {region.Name}.", Fx.One)], -1);
                }
                break;
        }
    }

    /// <summary>Takes a share of a wing's aircraft. Below a tenth of its strength it no longer exists as one.</summary>
    public static void Lose(World w, AirWing a, int share, List<EventCause> why, int causedBy)
    {
        if (a.Destroyed) return;
        long scaled = (long)a.Aircraft * share + a.LossRemainder;
        int lost = (int)Math.Min(a.Aircraft, scaled / Fx.One);
        a.LossRemainder = (int)(scaled % Fx.One);
        a.Aircraft -= lost;
        w.Countries[a.Country].AircraftLost += lost;
        if (a.Aircraft * 10 >= a.Def.Count) return;
        End(w, a, $"{a.Name} is spent", [.. why, new("Losses", $"Only {a.Aircraft} of {a.Def.Count} aircraft were left.", 9000)], causedBy, a.Aircraft + lost);
    }

    private static void End(World w, AirWing a, string headline, List<EventCause> why, int causedBy, int before)
    {
        w.Countries[a.Country].AircraftLost += a.Aircraft;
        PoliticsSystem.Tell(w, EventKind.WingLost, 2, headline, [a.Country], why, [new(a.Def.ShortName, "Aircraft", Fx.Number(before), "0")], causedBy >= 0 ? [causedBy] : [], [a.Base]);
        a.Aircraft = 0;
        a.Destroyed = true;
        (a.Mission, a.Target) = (AirMission.None, -1);
    }

    /// <summary>Its base has fallen. It flies to the nearest one still open, and leaves behind what cannot fly.</summary>
    private static void Evacuate(World w, AirWing a)
    {
        int[] from = w.Regions[a.Base].Def.Center;
        int best = -1;
        long nearest = long.MaxValue;
        // A base at the front is better than none.
        for (int front = 0; front < 2 && best < 0; front++)
        {
            foreach (var r in w.Regions)
            {
                if (!w.CanEnterFreely(a.Country, r.Index) || w.IsFrontFor(r.Index, a.Country) != (front == 1) || r.Infrastructure < 2500) continue;
                long dx = r.Def.Center[0] - from[0], dy = r.Def.Center[1] - from[1], distance = dx * dx + dy * dy;
                if (distance < nearest) (best, nearest) = (r.Index, distance);
            }
            if (Fx.Sqrt(nearest) > a.Type.RangeKm * 15L) best = -1;
        }
        int lostTo = w.LastControlEvent[a.Base];
        string place = w.Regions[a.Base].Name;
        if (best < 0)
        {
            End(w, a, $"{a.Name} is lost with its base in {place}", [new("Base overrun", "No friendly base was within reach.", Fx.One)], lostTo, a.Aircraft);
            return;
        }
        int left = a.Aircraft * 15 / 100;
        a.Aircraft -= left;
        w.Countries[a.Country].AircraftLost += left;
        a.Base = best;
        a.Readiness = Fx.Clamp(a.Readiness - 1500);
        PoliticsSystem.Tell(w, EventKind.WingMoved, 1, $"{a.Name} escapes to {w.Regions[best].Name}", [a.Country], [new("Base overrun", $"{place} was no longer open to it. {left} aircraft were left behind.", Fx.One)], [new(a.Def.ShortName, "Base", place, w.Regions[best].Name)], lostTo >= 0 ? [lostTo] : [], [best]);
    }

    private static void Replace(World w)
    {
        foreach (var c in w.Countries)
        {
            c.AircraftRemainder += c.Def.AircraftPer100Days;
            c.AircraftStock += c.AircraftRemainder / 100;
            c.AircraftRemainder %= 100;
            foreach (var a in w.Wings.Where(a => a.Country == c.Index && !a.Destroyed && a.Aircraft < a.Def.Count).OrderBy(a => Fx.Ratio(a.Aircraft, a.Def.Count)).ThenBy(a => a.Index))
            {
                int sent = Math.Min(c.AircraftStock, Math.Min(3, a.Def.Count - a.Aircraft));
                a.Aircraft += sent;
                c.AircraftStock -= sent;
            }
        }
    }
}
