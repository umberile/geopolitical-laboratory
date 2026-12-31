using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Ai;

/// <summary>
/// Operational command, every six hours. Each headquarters plans for its own formations and the ground
/// around them, one after another, so later ones see what earlier ones have ordered. A country without
/// headquarters is one command. A command rests tired formations, covers threatened
/// sectors, launches attacks it believes will succeed, and concentrates on the national objective.
/// It sees its own side exactly. Terrain, roads and fortifications are on the map for everyone, but
/// enemy forces are known only through intelligence estimates.
/// </summary>
internal sealed class OperationalAi
{
    private readonly World _w;
    private readonly Country _c;
    /// <summary>The headquarters that is planning, or null for national command.</summary>
    private readonly Command? _command;
    private readonly int _aggression, _attackThreshold, _objective;
    /// <summary>Regions this command is concerned with, or null for all of them.</summary>
    private readonly bool[]? _area;
    private readonly List<Formation> _own;
    /// <summary>Defensive power present in or heading to each region.</summary>
    private readonly long[] _held;
    private readonly long[] _need;
    private readonly int[] _stack;
    /// <summary>True if this command faces an enemy itself. One that does not is a reserve, and marches to the main effort.</summary>
    private readonly bool _hasFront;

    public static void Plan(World w, Country c)
    {
        if (!w.IsAtWar(c.Index)) return;
        var army = w.Formations.Where(f => !f.Destroyed && f.Country == c.Index).ToList();
        if (army.TrueForAll(f => f.Command < 0))
        {
            new OperationalAi(w, c, null, army, null).Run();
            return;
        }
        foreach (var group in army.GroupBy(f => f.Command).OrderBy(g => g.Key))
        {
            var command = group.Key < 0 ? null : w.Commands[group.Key];
            var own = group.ToList();
            new OperationalAi(w, c, command, own, Area(w, c.Index, command, own)).Run();
        }
        // Gaps that no headquarters looks after, those of allies in this war included, are the nation's concern.
        var beside = w.Countries.Select(o => w.FightsBeside(c.Index, o.Index)).ToArray();
        var covered = new bool[w.Regions.Length];
        var coveredByOwn = new bool[w.Regions.Length];
        foreach (var group in w.Formations.Where(f => !f.Destroyed && beside[f.Country]).GroupBy(f => (f.Country, f.Command)))
        {
            var area = Area(w, group.Key.Country, group.Key.Command < 0 ? null : w.Commands[group.Key.Command], group.ToList());
            for (int r = 0; r < covered.Length; r++)
            {
                covered[r] |= area[r];
                coveredByOwn[r] |= area[r] && group.Key.Country == c.Index;
            }
        }
        // Allies help at the front, but nobody guards another country's capital or depots behind it.
        var nation = new OperationalAi(w, c, null, army, null);
        nation.CoverThreatenedSectors(r => nation._need[r] == RearGuard ? !coveredByOwn[r] : !covered[r]);
    }

    /// <summary>
    /// The regions a command looks after: its sector and everything within reach of that. One without
    /// a sector goes by where its formations are.
    /// </summary>
    private static bool[] Area(World w, int country, Command? command, List<Formation> own)
    {
        var area = new bool[w.Regions.Length];
        var places = own.Select(f => f.Location).Distinct().ToList();
        var edge = command is { Sector.Count: > 0 } ? command.Sector.ToList() : places;
        foreach (int r in edge) area[r] = true;
        for (int step = 0; step < w.Rules.CommandReach; step++)
        {
            var next = new List<int>();
            foreach (var link in edge.SelectMany(r => w.Regions[r].Links))
            {
                if (area[link.Region] || !w.CanEnterFreely(country, link.Region)) continue;
                area[link.Region] = true;
                next.Add(link.Region);
            }
            edge = next;
        }
        foreach (int r in places) area[r] = true;
        return area;
    }

    private OperationalAi(World w, Country c, Command? command, List<Formation> own, bool[]? area)
    {
        _w = w;
        _c = c;
        _command = command;
        _own = own;
        _area = area;
        _aggression = command?.Aggression ?? c.Aggression;
        _attackThreshold = command?.AttackThreshold ?? c.AttackThreshold;
        _objective = command?.Objectives.FirstOrDefault(r => w.Hostile(c.Index, w.Regions[r].Controller), -1) is >= 0 and var goal ? goal : c.Objective;
        _held = new long[w.Regions.Length];
        _need = new long[w.Regions.Length];
        _stack = new int[w.Regions.Length];
        var beside = _w.Countries.Select(o => _w.FightsBeside(_c.Index, o.Index)).ToArray();
        foreach (var f in _w.Formations)
        {
            if (f.Destroyed || !beside[f.Country]) continue;
            int region = f.Order.Kind is OrderKind.Move or OrderKind.Retreat ? f.Order.Target : f.Location;
            _held[region] += CombatModel.PlanningPower(_w, f, attacking: false);
            if (f.Country == _c.Index) _stack[region]++;
        }
        for (int r = 0; r < _need.Length; r++) if (area is null || area[r]) _need[r] = Need(r);
        _hasFront = area is null || Enumerable.Range(0, area.Length).Any(r => area[r] && w.CanEnterFreely(c.Index, r) && w.IsFrontFor(r, c.Index));
    }

    private void Run()
    {
        RestTired();
        LaunchAttacks();
        CoverThreatenedSectors(_ => true);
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
            if (region.Controller != _c.Index || region.Owner != _c.Index) return 0;
            // A capital keeps a guard. Losing a depot can starve a whole army, so one just behind
            // the front does too.
            return region.Def.Capital || region.Def.DepotCapacity > 0 && region.Links.Any(l => _w.IsFrontFor(l.Region, _c.Index)) ? RearGuard : 0;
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
            if (_c.SupplyReach[r] == 0 || Starving(f) && _c.SupplyReach[r] < _c.SupplyReach[f.Location]) continue;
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
        for (; underway < _w.Rules.MaxAttacksPerCommand; underway++)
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
        bool homeland = region.Owner == _c.Index, allied = !homeland && _w.Friendly(_c.Index, region.Owner);
        int threshold = _c.Stance switch
        {
            Stance.Offensive => _attackThreshold,
            Stance.Limited => _attackThreshold * 12 / 10,
            _ when homeland => _attackThreshold * 13 / 10,
            // How far a country on the defensive goes for an ally depends on its commitment.
            _ when allied && _c.AllianceCommitment > 0 => Math.Min(1_000_000, Fx.Ratio(_attackThreshold * 13L / 10, _c.AllianceCommitment)),
            _ => 0,
        };
        if (threshold == 0) return null;
        threshold = (int)Fx.Mul(threshold, Fx.One + Caution(target));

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

        if (candidates.Count == 0) return null;
        long defense = ImaginedDefense(target);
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
            long required = Fx.Mul(_need[f.Location] - Math.Min(_need[f.Location], ThreatShare(target)), Fx.One - _aggression / 2);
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
        long value = 3000 + (relief ? 12_000 : 0) + (homeland ? 5000 : allied ? Fx.Mul(5000, _c.AllianceCommitment) : 0) + (region.Def.Capital ? 4000 : 0) + (region.Def.DepotCapacity > 0 ? 1500 : 0)
            + (target == axis ? 8000 : 0) + (target == _objective ? 4000 : 0);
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
        return Math.Max(1500, Fx.Mul(Fx.Mul(defense, Fx.One + dugIn), Isolation(region)));
    }

    /// <summary>
    /// What is left of a defence that has been cut off, as anyone with a map can work out. It falls by 3%
    /// a day since the last way out of the pocket closed. A pocket with a depot inside can hold out.
    /// </summary>
    private int Isolation(Region region)
    {
        int holder = region.Controller;
        var inside = new HashSet<int> { region.Index };
        var open = new Queue<int>(inside);
        long closed = 0;
        while (open.TryDequeue(out int r))
        {
            if (LogisticsSystem.CanDraw(_w, holder, _w.Regions[r])) return Fx.One;
            foreach (var link in _w.Regions[r].Links)
            {
                if (!_w.CanEnterFreely(holder, link.Region)) closed = Math.Max(closed, _w.LastControlTick[link.Region]);
                else if (inside.Add(link.Region)) open.Enqueue(link.Region);
            }
        }
        return (int)Math.Max(1500, Fx.One - (_w.Tick - closed) / 24 * 300);
    }

    private bool FitToAttack(Formation f)
    {
        if (f.Organization < 6000 || f.Fatigue > 6000 || f.Readiness < 5000) return false;
        for (int i = 0; i < f.Supplies.Count; i++) if (f.SupplyDays(i) < _w.Scenario.Supplies[i].DaysToAttack) return false;
        return true;
    }

    private long AlliedAttackPower(int target)
    {
        long power = 0, allied = 0;
        foreach (var f in _w.Formations)
        {
            if (f.Destroyed || f.Order.Kind != OrderKind.Attack || f.Order.Target != target) continue;
            // Other commands of the same army can be relied on. Allies count as far as they are trusted.
            if (f.Country == _c.Index) power += f.Command == (_command?.Index ?? -1) ? 0 : CombatModel.PlanningPower(_w, f, attacking: true);
            else if (_w.Allied[_c.Index, f.Country]) allied += CombatModel.PlanningPower(_w, f, attacking: true);
        }
        return power + Fx.Mul(allied, _c.AllianceCommitment);
    }

    private void Launch(AttackPlan plan, int axis)
    {
        string name = Name(plan.Target);
        var causes = new List<EventCause>
        {
            new("Favourable odds", $"The command estimates {Fx.Times(Math.Min(plan.Ratio, 99_000))} to 1 and wants {Fx.Times(plan.Wanted)} to 1.", Fx.One),
        };
        bool towardObjective = _objective >= 0 && (plan.Target == axis || plan.Target == _objective);
        if (towardObjective)
        {
            causes.Add(new("On the way to the objective", $"{name} {(plan.Target == _objective ? "is the objective" : $"opens the road to {Name(_objective)}")}.", 9000));
        }
        if (_w.Regions[plan.Target].Owner == _c.Index) causes.Add(new("Occupied homeland", $"{name} belongs to {_c.Name}.", 8000));
        else if (_w.Friendly(_c.Index, _w.Regions[plan.Target].Owner)) causes.Add(new("An ally's land", $"{name} belongs to {_w.Countries[_w.Regions[plan.Target].Owner].Name}.", 7000));
        if (plan.Relief) causes.Add(new("Supply line cut", $"Taking {name} would reconnect encircled formations to a depot.", 9500));
        if (Caution(plan.Target) > 0) causes.Add(new("Earlier attack failed", "The command wanted better odds than usual before trying again.", 5000));
        long age = (_w.Tick - _c.EstimateTick[plan.Target]) / 24;
        causes.Add(new("Intelligence", $"Terrain and fortifications are known. Enemy strength is an estimate{(age > 0 ? $" {age} days old" : "")} from a service rated {Fx.Percent(_c.IntelligenceReliability)} reliable.", 3000));

        int id = _w.Events.Add(new SimEvent
        {
            Id = _w.Events.NextId, Tick = _w.Tick, Kind = EventKind.AttackOrdered, Importance = 1,
            Headline = $"{_command?.Name ?? _c.Name} orders an attack on {name}",
            Countries = [_c.Index, _w.Regions[plan.Target].Controller],
            Regions = [plan.Target, .. plan.Force.Select(f => f.Location).Distinct()],
            Formations = plan.Force.Select(f => f.Index).ToArray(),
            Causes = causes,
            Changes = plan.Force.Select(f => new StateChange(f.Def.ShortName, "Orders", f.Order.Kind.ToString(), $"Attack {name}")).ToArray(),
            CausedBy = new[] { _c.Stance >= Stance.Limited ? _c.StanceEvent : -1, towardObjective && _objective == _c.Objective ? _c.ObjectiveEvent : -1 }.Where(e => e >= 0).ToArray(),
        });
        foreach (var f in plan.Force)
        {
            Orders.Issue(_w, f, OrderKind.Attack, plan.Target, $"Attacking {name} at estimated odds of {Fx.Times(Math.Min(plan.Ratio, 99_000))} to 1.", id);
        }
    }

    /// <summary>The first enemy region on the best road to the national objective, or -1.</summary>
    private int NextStepTowardObjective()
    {
        if (_objective < 0 || _c.Stance < Stance.Limited) return -1;
        var (distance, next) = PathFinder.Explore(_w, [_objective], (from, link) => StrategicAi.AdvanceCost(_w, _c, from, link));
        int start = -1;
        for (int r = 0; r < distance.Length; r++)
        {
            if (distance[r] == PathFinder.Unreachable || !_w.CanEnterFreely(_c.Index, r) || !_w.IsFrontFor(r, _c.Index)) continue;
            if (_area is not null && !_area[r] && _hasFront) continue;
            if (start < 0 || distance[r] < distance[start]) start = r;
        }
        while (start >= 0 && !_w.Hostile(_c.Index, _w.Regions[start].Controller)) start = next[start];
        return start;
    }

    // ---- Movement ---------------------------------------------------------------------------

    private void CoverThreatenedSectors(Func<int, bool> concerns)
    {
        var sectors = Enumerable.Range(0, _need.Length)
            .Where(r => concerns(r) && _held[r] < _need[r] * 8 / 10) // Small gaps are not worth a march. Real ones are filled completely.
            .OrderByDescending(r => _need[r] - _held[r]).ThenBy(r => r)
            .ToList();
        foreach (int sector in sectors)
        {
            if (_stack[sector] >= _w.Rules.StackLimit || !_own.Exists(f => CanMarch(f, sector))) continue;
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
                if (_need[f.Location] == RearGuard) continue; // Two guards would otherwise take turns forever.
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
        long wanted = Fx.Mul(ImaginedDefense(target), _attackThreshold * 12L / 10);

        var staging = region.Links.Select(l => l.Region).Where(r => _w.CanEnterFreely(_c.Index, r)).ToList();
        long gathered = 0;
        foreach (var f in _w.Formations)
        {
            if (f.Destroyed || f.Country != _c.Index) continue;
            int at = f.Order.Kind == OrderKind.Move ? f.Order.Target : f.Location;
            if (staging.Contains(at) && f.Organization >= 5000) gathered += CombatModel.PlanningPower(_w, f, attacking: true);
        }
        // Prefer staging areas the supply network reaches best.
        foreach (int area in staging.OrderByDescending(r => _c.SupplyReach[r]).ThenBy(r => r))
        {
            if (gathered >= wanted || _stack[area] >= _w.Rules.StackLimit || !_own.Exists(f => CanMarch(f, area))) continue;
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
            if (alreadyThere is not null && (alreadyThere.Contains(at) || f.Order.Kind == OrderKind.Rest)) continue;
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
