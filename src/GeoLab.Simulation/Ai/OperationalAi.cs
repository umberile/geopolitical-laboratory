using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Ai;

/// <summary>
/// The theater command of one country, every six hours. It rests tired formations, covers threatened
/// sectors, launches attacks it believes will succeed, and concentrates on the national objective.
/// It sees its own side exactly. Terrain, roads and fortifications are on the map for everyone, but
/// enemy forces are known only through intelligence estimates.
/// </summary>
internal sealed class OperationalAi
{
    private readonly World _w;
    private readonly Country _c;
    private readonly List<Formation> _own = [];
    /// <summary>Defensive power present in or heading to each region.</summary>
    private readonly long[] _held;
    private readonly long[] _need;
    private readonly int[] _stack;

    public static void Plan(World w, Country c)
    {
        if (w.IsAtWar(c.Index)) new OperationalAi(w, c).Run();
    }

    private OperationalAi(World w, Country c)
    {
        _w = w;
        _c = c;
        _held = new long[w.Regions.Length];
        _need = new long[w.Regions.Length];
        _stack = new int[w.Regions.Length];
    }

    private void Run()
    {
        foreach (var f in _w.Formations)
        {
            if (f.Destroyed || !_w.Friendly(_c.Index, f.Country)) continue;
            int region = f.Order.Kind is OrderKind.Move or OrderKind.Retreat ? f.Order.Target : f.Location;
            _held[region] += CombatModel.PlanningPower(_w, f, attacking: false);
            if (f.Country != _c.Index) continue;
            _own.Add(f);
            _stack[region]++;
        }
        for (int r = 0; r < _need.Length; r++) _need[r] = Need(r);

        RestTired();
        LaunchAttacks();
        CoverThreatenedSectors();
        RelieveOversizedGuards();
        Concentrate();
    }

    /// <summary>Resting formations are left alone unless they are starving, when waiting only makes things worse.</summary>
    private static bool IsFree(Formation f) =>
        !f.InBattle && (f.Order.Kind == OrderKind.Hold || f.Order.Kind == OrderKind.Rest && Starving(f));

    private static bool Starving(Formation f) => f.Supply >= SupplyStatus.Critical;

    /// <summary>A starving formation marches only toward better supply.</summary>
    private bool CanMarch(Formation f, int destination) =>
        IsFree(f) && f.Location != destination && f.Organization >= 5000 &&
        (!Starving(f) || _c.SupplyReach[destination] > _c.SupplyReach[f.Location]);

    private const long RearGuard = 4000;

    private long DefensePlan(Formation f) => CombatModel.PlanningPower(_w, f, attacking: false);

    /// <summary>Defensive power this command wants in a region, given what it believes it faces.</summary>
    private long Need(int r)
    {
        var region = _w.Regions[r];
        if (!_w.CanEnterFreely(_c.Index, r)) return 0;
        if (!_w.IsFrontFor(r, _c.Index))
        {
            // Losing a depot can starve a whole army, so one just behind the front keeps a guard.
            bool vital = region.Controller == _c.Index && region.Owner == _c.Index && (region.Def.DepotCapacity > 0 || region.Def.Capital);
            return vital && region.Links.Any(l => _w.IsFrontFor(l.Region, _c.Index)) ? RearGuard : 0;
        }
        long threat = 0;
        foreach (var link in region.Links) threat += ThreatShare(link.Region);
        int caution = _c.Stance switch { Stance.Offensive => 6000, Stance.Limited => 7500, _ => 9500 };
        long need = Fx.Mul(threat, caution) * Fx.One / _w.Rules.TerrainDefense[(int)region.Def.Terrain];
        if (region.Controller != _c.Index) return Fx.Mul(need, _c.AllianceCommitment);
        return Math.Max(need, region.Def.Capital || region.Def.DepotCapacity > 0 ? 8000 : 2500);
    }

    /// <summary>Enemy strength in a region, divided among the friendly regions it could attack.</summary>
    private long ThreatShare(int enemyRegion)
    {
        if (!_w.Hostile(_c.Index, _w.Regions[enemyRegion].Controller)) return 0;
        int exposed = 0;
        foreach (var link in _w.Regions[enemyRegion].Links) if (_w.CanEnterFreely(_c.Index, link.Region)) exposed++;
        return _c.EnemyEstimate[enemyRegion] / Math.Max(1, exposed);
    }

    // ---- Rest -------------------------------------------------------------------------------

    private void RestTired()
    {
        foreach (var f in _own)
        {
            if (f.InBattle) continue;
            if (f.Order.Kind == OrderKind.Rest)
            {
                if (Starving(f)) continue;
                if (f.Organization >= 7500 && f.Fatigue <= 3000)
                {
                    Orders.Issue(_w, f, OrderKind.Hold, -1, $"Rested and ready again in {Name(f.Location)}.");
                }
                else if (f.Order.IssuedTick + 24 * 12 < _w.Tick)
                {
                    Orders.Issue(_w, f, OrderKind.Hold, -1, $"Back on duty after twelve days, though organization is only {Fx.Percent(f.Organization)}.");
                }
                continue;
            }
            if (f.Order.Kind != OrderKind.Hold) continue;

            bool front = _w.IsFrontFor(f.Location, _c.Index);
            bool tired = f.Organization < (front ? 4500 : 6500) || f.Fatigue > 7000;
            bool starved = Starving(f);
            if (!tired && !starved) continue;
            string why = tired
                ? $"organization is {Fx.Percent(f.Organization)} and fatigue {Fx.Percent(f.Fatigue)}"
                : $"supplies are critical ({f.SupplyConstraint.TrimEnd('.')})";

            long power = DefensePlan(f);
            int rear = front && _held[f.Location] - power >= _need[f.Location] * 7 / 10 ? RearArea(f) : -1;
            if (rear >= 0)
            {
                Reassign(f, rear, $"Pulled out of the line to recover: {why}.");
            }
            else
            {
                Orders.Issue(_w, f, OrderKind.Rest, -1, $"Recovering in place: {why}.");
            }
        }
    }

    private int RearArea(Formation f)
    {
        int best = -1, bestScore = 0;
        foreach (var link in _w.Regions[f.Location].Links)
        {
            int r = link.Region;
            if (!_w.CanEnterFreely(_c.Index, r) || _w.IsFrontFor(r, _c.Index) || _stack[r] >= _w.Rules.StackLimit) continue;
            if (_c.SupplyReach[r] == 0) continue;
            // A formation can recover and guard a depot at the same time.
            int score = _c.SupplyReach[r] + (_need[r] > 0 ? 3000 : 0);
            if (score <= bestScore) continue;
            bestScore = score;
            best = r;
        }
        return best;
    }

    // ---- Attack -----------------------------------------------------------------------------

    private sealed record AttackPlan(int Target, List<Formation> Force, int Ratio, int Wanted, bool Relief, long Score);

    private void LaunchAttacks()
    {
        int underway = _own.Where(f => f.Order.Kind == OrderKind.Attack).Select(f => f.Order.Target).Distinct().Count();
        int axis = NextStepTowardObjective();
        for (; underway < _w.Rules.MaxAttacksPerCountry; underway++)
        {
            AttackPlan? best = null;
            for (int r = 0; r < _w.Regions.Length; r++)
            {
                if (!_w.Hostile(_c.Index, _w.Regions[r].Controller)) continue;
                if (_own.Exists(f => f.Order.Kind == OrderKind.Attack && f.Order.Target == r)) continue;
                var plan = Consider(r, axis);
                if (plan is not null && (best is null || plan.Score > best.Score)) best = plan;
            }
            if (best is null) return;
            Launch(best, axis);
        }
    }

    private AttackPlan? Consider(int target, int axis)
    {
        var region = _w.Regions[target];
        bool homeland = region.Owner == _c.Index;
        int threshold = _c.Stance switch
        {
            Stance.Offensive => _c.AttackThreshold,
            Stance.Limited => _c.AttackThreshold * 12 / 10,
            _ when homeland => _c.AttackThreshold * 13 / 10,
            _ => 0,
        };
        if (threshold == 0) return null;
        threshold = (int)Fx.Mul(threshold, Fx.One + Caution(target));

        long defense = ImaginedDefense(target);

        var candidates = new List<(Formation F, long Power)>();
        foreach (var link in region.Links)
        {
            if (!_w.CanEnterFreely(_c.Index, link.Region)) continue;
            int river = _w.Connections[link.Connection].Def.River ? _w.Rules.RiverPenalty : Fx.One;
            foreach (var f in _own)
            {
                if (f.Location == link.Region && IsFree(f) && FitToAttack(f))
                {
                    candidates.Add((f, Fx.Mul(CombatModel.PlanningPower(_w, f, attacking: true), river)));
                }
            }
        }

        int width = _w.Rules.TerrainFrontage[(int)region.Def.Terrain];
        var force = new List<Formation>();
        var thinned = new Dictionary<int, long>();
        long power = AlliedAttackPower(target);
        long enough = Fx.Mul(defense, threshold * 2L);
        foreach (var (f, p) in candidates.OrderByDescending(x => x.Power).ThenBy(x => x.F.Index))
        {
            if (force.Count >= width || power >= enough) break;
            // An attacking formation still half-covers its own sector. Bold commands accept thinner cover.
            long given = thinned.GetValueOrDefault(f.Location) + DefensePlan(f) / 2;
            long required = Fx.Mul(_need[f.Location] - Math.Min(_need[f.Location], ThreatShare(target)), Fx.One - _c.Aggression / 2);
            if (_held[f.Location] - given < required) continue;
            thinned[f.Location] = given;
            force.Add(f);
            power += p;
        }
        if (force.Count == 0) return null;
        int ratio = Fx.Ratio(power, defense);
        if (ratio < threshold) return null;

        // Reopening the road to a depot outweighs almost anything else.
        bool relief = force.Exists(f => _c.SupplyReach[f.Location] == 0) &&
            (homeland && region.Def.DepotCapacity > 0 || region.Links.Any(l => _c.SupplyReach[l.Region] > 0));
        long value = 3000 + (relief ? 12_000 : 0) + (homeland ? 5000 : 0) + (region.Def.Capital ? 4000 : 0) + (region.Def.DepotCapacity > 0 ? 1500 : 0)
            + (target == axis ? 8000 : 0) + (target == _c.Objective ? 4000 : 0);
        int reach = force.Max(f => _c.SupplyReach[f.Location]);
        return new AttackPlan(target, force, ratio, threshold, relief, value * Math.Min(ratio, 30_000) / Fx.One * (3000 + reach) / Fx.One);
    }

    /// <summary>Extra odds wanted because an attack here failed recently.</summary>
    private int Caution(int target)
    {
        const long memory = 24 * 10;
        long since = _c.SetbackTick[target];
        long left = since < 0 ? 0 : Math.Max(0, memory - (_w.Tick - since));
        return (int)(_w.Rules.SetbackCaution * left / memory);
    }

    /// <summary>
    /// The defence as this command pictures it: estimated strength behind known terrain, dug in for
    /// as long as the enemy has held the region.
    /// </summary>
    private long ImaginedDefense(int target)
    {
        var region = _w.Regions[target];
        long defense = Fx.Mul(_c.EnemyEstimate[target], _w.Rules.AssumedEnemyCondition);
        defense = Fx.Mul(defense, _w.Rules.TerrainDefense[(int)region.Def.Terrain]);
        defense = Fx.Mul(defense, Fx.One + region.Fortification);
        long hours = _w.LastControlTick[target] < 0 ? long.MaxValue / Fx.One : _w.Tick - _w.LastControlTick[target];
        int dugIn = (int)Math.Min(_w.Rules.MaxEntrenchment, Math.Min(hours, 10_000) * _w.Rules.EntrenchmentPerHour);
        return Math.Max(1500, Fx.Mul(defense, Fx.One + dugIn));
    }

    private bool FitToAttack(Formation f)
    {
        if (f.Organization < 6000 || f.Fatigue > 6000 || f.Readiness < 5000) return false;
        for (int i = 0; i < f.Supplies.Count; i++) if (f.SupplyDays(i) < _w.Scenario.Supplies[i].DaysToAttack) return false;
        return true;
    }

    private long AlliedAttackPower(int target)
    {
        long power = 0;
        foreach (var f in _w.Formations)
        {
            if (!f.Destroyed && f.Country != _c.Index && _w.Allied[_c.Index, f.Country] &&
                f.Order.Kind == OrderKind.Attack && f.Order.Target == target)
            {
                power += CombatModel.PlanningPower(_w, f, attacking: true);
            }
        }
        return Fx.Mul(power, _c.AllianceCommitment);
    }

    private void Launch(AttackPlan plan, int axis)
    {
        string name = Name(plan.Target);
        var causes = new List<EventCause>
        {
            new("Favourable odds", $"The command estimates {Fx.Times(Math.Min(plan.Ratio, 99_000))} to 1 and wants {Fx.Times(plan.Wanted)} to 1.", Fx.One),
        };
        bool towardObjective = _c.Objective >= 0 && (plan.Target == axis || plan.Target == _c.Objective);
        if (towardObjective)
        {
            causes.Add(new("On the way to the objective", $"{name} {(plan.Target == _c.Objective ? "is the national objective" : $"opens the road to {Name(_c.Objective)}")}.", 9000));
        }
        if (_w.Regions[plan.Target].Owner == _c.Index) causes.Add(new("Occupied homeland", $"{name} belongs to {_c.Name}.", 8000));
        if (plan.Relief) causes.Add(new("Supply line cut", $"Taking {name} would reconnect encircled formations to a depot.", 9500));
        if (Caution(plan.Target) > 0) causes.Add(new("Earlier attack failed", "The command wanted better odds than usual before trying again.", 5000));
        long age = (_w.Tick - _c.EstimateTick[plan.Target]) / 24;
        causes.Add(new("Intelligence", $"Terrain and fortifications are known. Enemy strength is an estimate{(age > 0 ? $" {age} days old" : "")} from a service rated {Fx.Percent(_c.IntelligenceReliability)} reliable.", 3000));

        int id = _w.Events.Add(new SimEvent
        {
            Id = _w.Events.NextId, Tick = _w.Tick, Kind = EventKind.AttackOrdered, Importance = 1,
            Headline = $"{_c.Name} orders an attack on {name}",
            Countries = [_c.Index, _w.Regions[plan.Target].Controller],
            Regions = [plan.Target, .. plan.Force.Select(f => f.Location).Distinct()],
            Formations = plan.Force.Select(f => f.Index).ToArray(),
            Causes = causes,
            Changes = plan.Force.Select(f => new StateChange(f.Def.ShortName, "Orders", f.Order.Kind.ToString(), $"Attack {name}")).ToArray(),
            CausedBy = new[] { _c.Stance >= Stance.Limited ? _c.StanceEvent : -1, towardObjective ? _c.ObjectiveEvent : -1 }.Where(e => e >= 0).ToArray(),
        });
        foreach (var f in plan.Force)
        {
            Orders.Issue(_w, f, OrderKind.Attack, plan.Target, $"Attacking {name} at estimated odds of {Fx.Times(Math.Min(plan.Ratio, 99_000))} to 1.", id);
        }
    }

    /// <summary>The first enemy region on the best road to the national objective, or -1.</summary>
    private int NextStepTowardObjective()
    {
        if (_c.Objective < 0 || _c.Stance < Stance.Limited) return -1;
        var (distance, next) = PathFinder.Explore(_w, [_c.Objective], (from, link) => StrategicAi.AdvanceCost(_w, _c, from, link));
        int start = -1;
        for (int r = 0; r < distance.Length; r++)
        {
            if (distance[r] == PathFinder.Unreachable || !_w.CanEnterFreely(_c.Index, r) || !_w.IsFrontFor(r, _c.Index)) continue;
            if (start < 0 || distance[r] < distance[start]) start = r;
        }
        while (start >= 0 && !_w.Hostile(_c.Index, _w.Regions[start].Controller)) start = next[start];
        return start;
    }

    // ---- Movement ---------------------------------------------------------------------------

    private void CoverThreatenedSectors()
    {
        var sectors = Enumerable.Range(0, _need.Length)
            .Where(r => _held[r] < _need[r] * 8 / 10) // Small gaps are not worth a march. Real ones are filled completely.
            .OrderByDescending(r => _need[r] - _held[r]).ThenBy(r => r)
            .ToList();
        foreach (int sector in sectors)
        {
            var (distance, _) = PathFinder.ToDestination(_w, _c.Index, sector);
            while (_held[sector] < _need[sector] && _stack[sector] < _w.Rules.StackLimit)
            {
                var f = NearestSpare(distance, sector) ?? NearestFromStrongerSector(distance, sector);
                if (f is null) break;
                Reassign(f, sector, _held[sector] == 0
                    ? $"Covering {Name(sector)}, which nothing was holding."
                    : $"Reinforcing {Name(sector)}, held at {Fx.Percent(Fx.Ratio(_held[sector], _need[sector]))} of the strength the command wants.");
            }
        }
    }

    /// <summary>Lets a weaker formation take over a rear depot, so a strong one is not tied down there.</summary>
    private void RelieveOversizedGuards()
    {
        for (int r = 0; r < _need.Length; r++)
        {
            if (_need[r] != RearGuard) continue;
            var guard = _own.Find(f => f.Location == r && f.Order.Kind == OrderKind.Hold && DefensePlan(f) > RearGuard * 2);
            if (guard is null || _held[r] - DefensePlan(guard) >= RearGuard) continue;
            var (distance, _) = PathFinder.ToDestination(_w, _c.Index, r);
            Formation? relief = null;
            foreach (var f in _own)
            {
                long power = DefensePlan(f);
                if (!CanMarch(f, r) || power < RearGuard || power * 3 > DefensePlan(guard) * 2) continue;
                if (distance[f.Location] == PathFinder.Unreachable || _held[f.Location] - power < _need[f.Location]) continue;
                if (relief is null || distance[f.Location] < distance[relief.Location]) relief = f;
            }
            if (relief is not null) Reassign(relief, r, $"Taking over the guard of {Name(r)}, so {guard.Def.ShortName} can fight elsewhere.");
        }
    }

    private void Concentrate()
    {
        int target = NextStepTowardObjective();
        if (target < 0) return;
        var region = _w.Regions[target];
        long wanted = Fx.Mul(ImaginedDefense(target), _c.AttackThreshold * 12L / 10);

        var staging = region.Links.Select(l => l.Region).Where(r => _w.CanEnterFreely(_c.Index, r)).ToList();
        long gathered = 0;
        foreach (var f in _own)
        {
            int at = f.Order.Kind == OrderKind.Move ? f.Order.Target : f.Location;
            if (staging.Contains(at) && f.Organization >= 5000) gathered += CombatModel.PlanningPower(_w, f, attacking: true);
        }
        // Prefer staging areas the supply network reaches best.
        foreach (int area in staging.OrderByDescending(r => _c.SupplyReach[r]).ThenBy(r => r))
        {
            var (distance, _) = PathFinder.ToDestination(_w, _c.Index, area);
            while (gathered < wanted && _stack[area] < _w.Rules.StackLimit)
            {
                var f = NearestSpare(distance, area, staging);
                if (f is null) break;
                gathered += CombatModel.PlanningPower(_w, f, attacking: true);
                Reassign(f, area, $"Concentrating in {Name(area)} for an attack on {Name(target)}.");
            }
        }
    }

    /// <summary>The closest fit formation whose current sector can do without it.</summary>
    private Formation? NearestSpare(long[] distance, int destination, List<int>? alreadyThere = null)
    {
        Formation? best = null;
        foreach (var f in _own)
        {
            int at = f.Location;
            if (!CanMarch(f, destination) || distance[at] == PathFinder.Unreachable) continue;
            if (alreadyThere is not null && alreadyThere.Contains(at)) continue;
            if (_need[at] > 0 && _held[at] - DefensePlan(f) < _need[at]) continue;
            if (best is null || distance[at] < distance[best.Location]) best = f;
        }
        return best;
    }

    /// <summary>
    /// When nothing is truly spare, takes from a sector that would still be better covered than the
    /// one in need. An even line beats a strong one with a hole in it.
    /// </summary>
    private Formation? NearestFromStrongerSector(long[] distance, int sector)
    {
        const int margin = 2000;
        int coverage = Fx.Ratio(_held[sector], _need[sector]);
        Formation? best = null;
        foreach (var f in _own)
        {
            int at = f.Location;
            if (!CanMarch(f, sector) || distance[at] == PathFinder.Unreachable || _need[at] == 0) continue;
            if (Fx.Ratio(_held[at] - DefensePlan(f), _need[at]) < coverage + margin) continue;
            if (best is null || distance[at] < distance[best.Location]) best = f;
        }
        return best;
    }

    private void Reassign(Formation f, int destination, string reason)
    {
        long power = DefensePlan(f);
        _held[f.Location] -= power;
        _held[destination] += power;
        _stack[f.Location]--;
        _stack[destination]++;
        Orders.Issue(_w, f, OrderKind.Move, destination, reason);
    }

    private string Name(int region) => _w.Regions[region].Name;
}
