using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Ai;

/// <summary>How one leadership weighs a war against one country. Above zero it would begin it.</summary>
public sealed record WarAssessment(int Country, int Target, int Balance, int Ratio, IReadOnlyList<EventCause> For, IReadOnlyList<EventCause> Against);

/// <summary>Everyone's strength and who can reach whom, worked out once and used for many judgements.</summary>
public sealed class BalanceOfPower
{
    internal long[] Power { get; }
    /// <summary>Share of its people each army has with its formations.</summary>
    internal int[] Manned { get; }
    internal bool[,] Contact { get; }

    public BalanceOfPower(World w)
    {
        int n = w.Countries.Length;
        Power = new long[n];
        Contact = new bool[n, n];
        long[] serving = new long[n], full = new long[n];
        var present = new HashSet<int>[w.Regions.Length];
        foreach (var r in w.Regions) present[r.Index] = [r.Controller];
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            Power[f.Country] += CombatModel.PlanningPower(w, f, attacking: true);
            serving[f.Country] += f.Personnel;
            full[f.Country] += Fx.Mul(f.Template.Personnel, f.Def.Strength);
            present[f.Location].Add(f.Country);
        }
        Manned = [.. serving.Select((s, i) => Math.Min(Fx.One, Fx.Ratio(s, full[i])))];
        foreach (var road in w.Connections)
        {
            foreach (int x in present[road.A]) Contact[x, w.Regions[road.B].Controller] = true;
            foreach (int x in present[road.B]) Contact[x, w.Regions[road.A].Controller] = true;
        }
    }
}

/// <summary>
/// Decisions about war and peace, once a day. Every leadership weighs reasons for and against, and the
/// same calculation explains to the player why there is peace or war. No outcome is written anywhere.
/// </summary>
public static class Diplomacy
{
    private const long Day = 24;

    internal static void Daily(World w)
    {
        var balance = new BalanceOfPower(w);
        Crises(w, balance);
        ConsiderWars(w, balance);
        ConsiderSanctions(w);
        ConsiderPeace(w);
        ConsiderLeaving(w);
    }

    // ---- Weighing a war ---------------------------------------------------------------------

    /// <summary>The war this country is closest to starting, or null if it can reach nobody.</summary>
    public static WarAssessment? Closest(World w, BalanceOfPower balance, int country)
    {
        WarAssessment? best = null;
        foreach (var o in w.Countries)
        {
            if (!CouldAttack(w, balance, country, o.Index)) continue;
            var a = Assess(w, balance, country, o.Index);
            if (best is null || a.Balance > best.Balance) best = a;
        }
        return best;
    }

    private static bool CouldAttack(World w, BalanceOfPower balance, int c, int r) =>
        c != r && !w.Allied[c, r] && !w.AtWar[c, r] && balance.Power[c] > 0 && balance.Contact[c, r];

    /// <summary>Strength of both sides as this leadership sees it. Allies count as far as they can be trusted.</summary>
    private static (int Ratio, int AlliedShare) Odds(World w, BalanceOfPower balance, Country c, int r)
    {
        long own = balance.Power[c.Index], helpers = 0, foe = balance.Power[r];
        foreach (var o in w.Countries)
        {
            if (o.Index == c.Index || o.Index == r) continue;
            bool ours = w.Sworn(c.Index, o.Index), theirs = w.Sworn(r, o.Index);
            if (ours && !theirs) helpers += Fx.Mul(balance.Power[o.Index], c.AllianceCommitment);
            else if (theirs && !ours) foe += Fx.Mul(balance.Power[o.Index], 9000);
        }
        // Estimates of a rival are off by the same amount for a month at a time.
        int spread = (Fx.One - c.IntelligenceReliability) / 2;
        foe = Fx.Mul(foe, Fx.One + w.Random.Range(RandomStream.StrategicEstimate, w.Tick / (30 * Day), c.Index, r, -spread, spread));
        return (Math.Min(100_000, Fx.Ratio(own + helpers, foe)), helpers == 0 ? 0 : Fx.Ratio(helpers, own + helpers));
    }

    /// <summary>The most a nuclear answer weighs, and whose it would be.</summary>
    private static (int Weight, int By) Retaliation(World w, int c, int r)
    {
        int weight = 0, by = -1;
        foreach (var o in w.Countries)
        {
            if (o.BattlefieldWeapons + o.StrategicWeapons == 0 || w.Allied[c, o.Index]) continue;
            int belief = o.Index == r ? Fx.One : w.Sworn(r, o.Index) ? o.AllianceCommitment : 0;
            if (belief > 0 && o.NuclearStep >= NuclearStep.Threat) belief = belief * 12 / 10;
            if (belief > weight) (weight, by) = (belief, o.Index);
        }
        return ((int)Fx.Mul(w.Rules.NuclearDeterrence, weight), by);
    }

    public static WarAssessment Assess(World w, BalanceOfPower balance, int country, int target)
    {
        var c = w.Countries[country];
        var r = w.Countries[target];
        var rules = w.Rules;
        List<EventCause> reasons = [], doubts = [];
        void For(string factor, long weight, string detail) { if (weight > 0) reasons.Add(new(factor, detail, (int)weight)); }
        void Against(string factor, long weight, string detail) { if (weight > 0) doubts.Add(new(factor, detail, (int)weight)); }

        var claim = c.Def.Objectives.Where(o => o.Claim > 0).Select(o => (o.Claim, Region: w.Regions.First(x => x.Def.Id == o.Region))).Where(x => x.Region.Controller == target).OrderByDescending(x => x.Claim).FirstOrDefault();
        // Occupied homeland is a claim that needs no scenario to say so.
        var lost = w.Regions.FirstOrDefault(x => x.Owner == country && x.Controller == target);
        if (lost is not null) For("Lost homeland", Fx.Mul(6000, Fx.Lerp(5000, Fx.One, c.Aggression)), $"{lost.Name} is held by {r.Name}.");
        if (claim.Region is not null && lost is null) For("Claim", Fx.Mul(claim.Claim, Fx.Lerp(3000, Fx.One, c.Aggression)), $"It wants {claim.Region.Name}.");

        int opinion = w.Opinions[country, target], tension = w.Tensions[country, target];
        For("Hostility", (5000 - opinion) * 4L / 10, $"Opinion of {r.Name} is {Fx.Percent(opinion)}.");
        int rivalArmy = Math.Max(r.Mobilization, w.Countries.Where(o => w.Sworn(target, o.Index)).Select(o => o.Mobilization).DefaultIfEmpty(0).Max());
        long fear = tension <= 5500 ? 0 : Fx.Mul(Fx.Mul(rules.FearOfAttack, Fx.Ratio(tension - 5500, 4500)), 5000 + rivalArmy / 2);
        For("Fear of being struck first", fear, $"Tension is {Fx.Percent(tension)}, and the other side has called up {Fx.Percent(rivalArmy)} of its reservists.");

        var (ratio, alliedShare) = Odds(w, balance, c, target);
        int wanted = 16_000 - Fx.Lerp(0, 8000, c.Aggression);
        long margin = Math.Clamp((ratio - wanted) / 3, -6000, 3000);
        string odds = $"Believed to be {Fx.Times(ratio)} to 1 on land. This leadership wants {Fx.Times(wanted)}.";
        For("Favourable balance of forces", margin, odds);
        Against("Unfavourable balance of forces", -margin, odds);

        var (retaliation, by) = Retaliation(w, country, target);
        if (by >= 0) Against("Nuclear retaliation", retaliation, by == target ? $"{r.Name} could answer with nuclear weapons." : $"{w.Countries[by].Name} could answer for its ally with nuclear weapons.");
        Against("Weight of the decision", rules.WarCaution + Fx.Mul(rules.WarCaution / 2, alliedShare),
            alliedShare >= 5000 ? "No leadership starts a war lightly, least of all one that depends on its allies." : "No leadership starts a war lightly.");
        long trade = c.Partners.Where(p => p.Country == target || w.Sworn(target, p.Country)).Sum(p => (long)p.Share);
        Against("Trade at stake", trade * 2, $"{Fx.Percent((int)Math.Min(Fx.One, trade))} of its economy depends on the other side.");
        string[] promises = [.. w.Promises(country, target).Select(i => w.Scenario.Politics!.Treaties[i].Name)];
        Against("Treaties", promises.Length == 0 ? 0 : rules.TreatyWeight + (promises.Length - 1) * rules.TreatyWeight / 3, $"It has promised peace: {string.Join(", ", promises)}.");
        Against("Armistice", w.InTruce(country, target) ? 4000 : 0, $"An armistice with {r.Name} is in force.");
        Against("Reservists not called up", (Fx.One - balance.Manned[country]) * 6L / 10, $"Its formations have {Fx.Percent(balance.Manned[country])} of their people.");
        Against("Unrest at home", (5000 - c.Stability) * 8L / 10, $"Stability is {Fx.Percent(c.Stability)}.");
        Against("Weak support for war", (6000 - c.WarSupport) / 2, $"War support is {Fx.Percent(c.WarSupport)}.");
        Against("Already at war", w.IsAtWar(country) ? 5000 : 0, "It is fighting elsewhere.");

        int total = reasons.Sum(x => x.Weight) - doubts.Sum(x => x.Weight);
        return new(country, target, total, ratio, CombatModel.Strongest(reasons, 8), CombatModel.Strongest(doubts, 12));
    }

    // ---- Crises -----------------------------------------------------------------------------

    private static bool SameDispute(World w, Crisis k, int a, int b)
    {
        bool Beside(int x, int y) => x == y || w.Allied[x, y];
        return Beside(k.A, a) && Beside(k.B, b) || Beside(k.A, b) && Beside(k.B, a);
    }

    private static void Crises(World w, BalanceOfPower balance)
    {
        int n = w.Countries.Length;
        while (true)
        {
            int first = -1, second = -1;
            for (int a = 0; a < n; a++)
            {
                for (int b = a + 1; b < n; b++)
                {
                    if (w.Tensions[a, b] < w.Rules.CrisisTension || w.AtWar[a, b] || w.Allied[a, b] || first >= 0 && w.Tensions[a, b] <= w.Tensions[first, second]) continue;
                    if (w.OpenCrises.Exists(k => SameDispute(w, k, a, b)) || w.OpenWars.Exists(k => OnOppositeSides(w, k, a, b))) continue;
                    (first, second) = (a, b);
                }
            }
            if (first < 0) break;
            var crisis = new Crisis { A = first, B = second, StartTick = w.Tick };
            int cause = w.TensionEvent[first, second];
            crisis.StartEvent = crisis.LastEvent = PoliticsSystem.Tell(w, EventKind.CrisisBegan, 3, $"Crisis between {w.Countries[first].Name} and {w.Countries[second].Name}", [first, second],
                [new("Tension", $"It reached {Fx.Percent(w.Tensions[first, second])}. Normal between them is {Fx.Percent(w.UsualTension[first, second])}.", Fx.One)], causedBy: cause >= 0 ? [cause] : []);
            w.OpenCrises.Add(crisis);
        }

        foreach (var k in w.OpenCrises.ToArray())
        {
            if (w.AtWar[k.A, k.B] || w.Allied[k.A, k.B])
            {
                w.OpenCrises.Remove(k);
                continue;
            }
            if (w.Tensions[k.A, k.B] < w.Rules.CrisisTension * 3 / 4)
            {
                w.OpenCrises.Remove(k);
                PoliticsSystem.Tell(w, EventKind.CrisisEased, 3, $"The crisis between {w.Countries[k.A].Name} and {w.Countries[k.B].Name} passes", [k.A, k.B],
                    [new("Tension eased", $"It fell to {Fx.Percent(w.Tensions[k.A, k.B])} after {(w.Tick - k.StartTick) / Day} days.", Fx.One)], causedBy: [k.StartEvent, .. k.LastEvent != k.StartEvent ? new[] { k.LastEvent } : []]);
                continue;
            }
            k.PostureA = Act(w, balance, k, k.A, k.B, k.PostureA);
            k.PostureB = Act(w, balance, k, k.B, k.A, k.PostureB);
        }
    }

    /// <summary>One leadership's conduct today: raise the stakes, stand firm, or look for a way out.</summary>
    private static Posture Act(World w, BalanceOfPower balance, Crisis k, int self, int other, Posture before)
    {
        var a = Assess(w, balance, self, other);
        var c = w.Countries[self];
        long nerve = c.Aggression * 4L / 10 + Math.Clamp((a.Ratio - 10_000) / 4, -1500, 1500) + (a.For.FirstOrDefault(x => x.Factor is "Claim" or "Lost homeland")?.Weight ?? 0) / 3;
        long fear = a.Against.Where(x => x.Factor is "Nuclear retaliation").Sum(x => (long)x.Weight) * 4 / 10 + a.Against.Where(x => x.Factor is "Trade at stake" or "Unrest at home" or "Weak support for war").Sum(x => (long)x.Weight) / 2
            + Math.Max(0, w.Tensions[self, other] - 7000) / 3;
        // Moods last for days: whoever has the leader's ear this week.
        long mood = nerve - fear + w.Random.Range(RandomStream.CrisisPosture, (w.Tick - k.StartTick) / (5 * Day) + k.StartTick * 1000, self, other, -w.Rules.CrisisLuck, w.Rules.CrisisLuck);
        var posture = mood > 2000 ? Posture.Escalate : mood < -1000 ? Posture.Conciliate : Posture.Firm;
        int strain = posture switch { Posture.Escalate => 400, Posture.Conciliate => -250, _ => 0 };
        if (strain != 0) PoliticsSystem.Strain(w, self, other, strain, 0, -1);
        if (posture == before || posture == Posture.Firm) return posture;

        bool raise = posture == Posture.Escalate;
        List<EventCause> causes = [new(raise ? "Nerve" : "Caution", raise ? $"Its leaders believed they could win the test of wills. Aggression is {Fx.Percent(c.Aggression)}." : "Its leaders feared what further steps would lead to.", raise ? 6000 : 3000)];
        causes.AddRange((raise ? a.For : a.Against).Take(3));
        k.LastEvent = PoliticsSystem.Tell(w, EventKind.CrisisStep, 2, raise ? $"{c.Name} raises the stakes against {w.Countries[other].Name}" : $"{c.Name} looks for a way out of the crisis with {w.Countries[other].Name}",
            [self, other], CombatModel.Strongest(causes, 4), causedBy: [k.LastEvent]);
        if (raise)
        {
            w.TensionEvent[self, other] = w.TensionEvent[other, self] = k.LastEvent;
            NuclearSystem.ConsiderThreatInCrisis(w, c, other, k.LastEvent);
        }
        return posture;
    }

    // ---- Going to war -----------------------------------------------------------------------

    private static bool OnOppositeSides(World w, War k, int a, int b)
    {
        bool Beside(List<int> side, int x) => side.Exists(y => x == y || w.Allied[x, y]);
        return Beside(k.AttackerSide, a) && Beside(k.DefenderSide, b) || Beside(k.AttackerSide, b) && Beside(k.DefenderSide, a);
    }

    private static void ConsiderWars(World w, BalanceOfPower balance)
    {
        // Everyone makes up their mind first, and the most determined moves first.
        var decided = new List<WarAssessment>();
        foreach (var c in w.Countries)
        {
            WarAssessment? best = null;
            foreach (var r in w.Countries)
            {
                // Nobody goes to war with a country it has no quarrel with.
                if (!CouldAttack(w, balance, c.Index, r.Index) || w.Tensions[c.Index, r.Index] < 3000 && w.Opinions[c.Index, r.Index] > 4000) continue;
                // Having stayed out of a war, it does not enter through the back door.
                if (w.OpenWars.Exists(k => OnOppositeSides(w, k, c.Index, r.Index))) continue;
                var a = Assess(w, balance, c.Index, r.Index);
                if (a.Balance > 0 && (best is null || a.Balance > best.Balance)) best = a;
            }
            if (best is not null) decided.Add(best);
        }
        foreach (var best in decided.OrderByDescending(a => a.Balance).ThenBy(a => a.Country))
        {
            if (!CouldAttack(w, balance, best.Country, best.Target) || w.OpenWars.Exists(k => OnOppositeSides(w, k, best.Country, best.Target))) continue;
            var crisis = w.OpenCrises.Find(k => SameDispute(w, k, best.Country, best.Target));
            int prompt = crisis?.LastEvent ?? w.TensionEvent[best.Country, best.Target];
            List<EventCause> causes = [.. best.For.Take(3)];
            if (best.Against.Count > 0) causes.Add(new("Weighed against it", $"{best.Against[0].Factor}: {best.Against[0].Detail}", 1));
            StartWar(w, best.Country, best.Target, causes, prompt >= 0 ? [prompt] : []);
        }
    }

    /// <summary>Begins a war between two countries. Each of their allies then decides for itself.</summary>
    internal static int StartWar(World w, int attacker, int defender, List<EventCause> causes, int[] causedBy)
    {
        var war = new War { Attacker = attacker, Defender = defender, StartTick = w.Tick };
        war.AttackerSide.Add(attacker);
        war.DefenderSide.Add(defender);
        w.OpenWars.Add(war);
        var broken = Oppose(w, attacker, defender);
        war.StartEvent = PoliticsSystem.Tell(w, EventKind.WarBegan, 3, $"{w.Countries[attacker].Name} goes to war with {w.Countries[defender].Name}", [attacker, defender], causes,
            Broken(broken), causedBy);
        CallAllies(w, war, war.DefenderSide, war.AttackerSide, defender, attacked: true);
        CallAllies(w, war, war.AttackerSide, war.DefenderSide, attacker, attacked: false);
        w.OpenCrises.RemoveAll(k => w.AtWar[k.A, k.B]);
        return war.StartEvent;
    }

    /// <summary>Puts two countries at war, and returns the treaties that this breaks.</summary>
    private static string[] Oppose(World w, int a, int b)
    {
        foreach (int x in new[] { a, b }) if (!w.IsAtWar(x)) w.Countries[x].CasualtiesBeforeWar = w.Countries[x].Casualties;
        string[] broken = [.. w.BreakPromises(a, b).Select(i => w.Scenario.Politics!.Treaties[i].Name)];
        w.TruceUntil[a, b] = w.TruceUntil[b, a] = 0;
        w.AtWar[a, b] = w.AtWar[b, a] = true;
        w.Tensions[a, b] = w.Tensions[b, a] = Fx.One;
        w.Guests[a, b] = w.Guests[b, a] = false;
        return broken;
    }

    private static StateChange[] Broken(IEnumerable<string> treaties) => [.. treaties.Distinct().Select(t => new StateChange(t, "Treaty", "In force", "Broken"))];

    private static void CallAllies(World w, War war, List<int> side, List<int> enemies, int leader, bool attacked)
    {
        var joining = new List<int>();
        var details = new List<EventCause>();
        foreach (var x in w.Countries)
        {
            if (!w.Sworn(leader, x.Index) || side.Contains(x.Index) || enemies.Contains(x.Index) || enemies.Exists(e => w.Allied[x.Index, e])) continue;
            bool garrisoned = w.Formations.Any(f => !f.Destroyed && f.Country == leader && w.Regions[f.Location].Owner == x.Index);
            int opinion = w.Opinions[leader, x.Index];
            List<EventCause> reasons =
            [
                new("Commitment", $"Commitment to the alliance is {Fx.Percent(x.AllianceCommitment)}.", x.AllianceCommitment * 6 / 10),
                new("Public support", $"War support is {Fx.Percent(x.WarSupport)}.", x.WarSupport / 5),
                new("Opinion of the ally", $"Opinion of {w.Countries[leader].Name} is {Fx.Percent(opinion)}.", opinion / 10),
            ];
            if (attacked) reasons.Add(new("An ally was attacked", "The promise of mutual defence was made for this.", 2500));
            if (garrisoned) reasons.Add(new("Allied troops on its soil", $"Forces of {w.Countries[leader].Name} stood in the country.", 1500));
            long score = reasons.Sum(r => (long)r.Weight) - Math.Max(0, 5000 - x.Stability) / 2 + w.Random.Range(RandomStream.AllianceDecision, w.Tick, x.Index, leader, -1000, 1000);
            const int enough = 5500;
            if (score >= enough)
            {
                joining.Add(x.Index);
                continue;
            }
            // Weak reasons are what kept it out.
            var why = reasons.Where(r => r.Factor is "Commitment" or "Public support" or "Opinion of the ally").Select(r => r with { Weight = Fx.One - r.Weight }).ToList();
            if (!attacked) why.Add(new("Not a defensive war", $"{w.Countries[leader].Name} had started it.", 9000));
            w.Opinions[leader, x.Index] = w.Opinions[x.Index, leader] = Fx.Clamp(opinion - 2500);
            PoliticsSystem.Tell(w, EventKind.AllianceDecision, 3, $"{x.Name} stays out of the war, despite its alliance with {w.Countries[leader].Name}", [x.Index, leader], CombatModel.Strongest(why, 4), causedBy: [war.StartEvent]);
        }
        if (joining.Count == 0) return;
        var broken = new List<string>();
        foreach (int x in joining)
        {
            side.Add(x);
            foreach (int e in enemies) if (!w.Allied[x, e] && !w.AtWar[x, e]) broken.AddRange(Oppose(w, x, e));
        }
        string names = List(w, joining);
        PoliticsSystem.Tell(w, EventKind.AllianceDecision, 3, $"{names} {(joining.Count == 1 ? "joins" : "join")} the war beside {w.Countries[leader].Name}", [.. joining, leader],
            [new("Mutual defence", attacked ? "They had promised to defend each other, and their leaders kept the promise." : $"Their leaders followed {w.Countries[leader].Name}, though it had started the war.", Fx.One)], Broken(broken), [war.StartEvent]);
    }

    internal static string List(World w, IReadOnlyList<int> countries)
    {
        string[] names = [.. countries.Select(c => w.Countries[c].Name)];
        return names.Length < 2 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }

    // ---- Pressure short of war --------------------------------------------------------------

    private static void ConsiderSanctions(World w)
    {
        int n = w.Countries.Length;
        for (int c = 0; c < n; c++)
        {
            if ((w.Tick / Day + c) % 7 != 0) continue;
            for (int r = 0; r < n; r++)
            {
                if (r == c || w.AtWar[c, r] || w.Allied[c, r]) continue;
                int share = w.Countries[c].Partners.FirstOrDefault(p => p.Country == r).Share, tension = w.Tensions[c, r], opinion = w.Opinions[c, r];
                var aggression = w.OpenWars.Find(k => k.Attacker == r && k.DefenderSide.Exists(d => w.Opinions[c, d] >= 5500 || w.Allied[c, d]));
                bool wanted = w.Scenario.Politics!.Trade.Count > 0 && share < 1000 && (tension >= 6500 && opinion < 3500 || aggression is not null);
                if (!w.Sanctioning[c, r] && wanted)
                {
                    w.Sanctioning[c, r] = true;
                    int cause = aggression?.StartEvent ?? w.TensionEvent[c, r];
                    // The first to act is news. Allies who follow are detail.
                    bool first = !w.Countries.Any(o => o.Index != c && w.Sanctioning[o.Index, r] && w.Allied[o.Index, c]);
                    PoliticsSystem.Tell(w, EventKind.Sanctions, first ? 2 : 1, $"{w.Countries[c].Name} imposes sanctions on {w.Countries[r].Name}", [c, r],
                    [
                        aggression is not null ? new("Aggression", $"{w.Countries[r].Name} had attacked {w.Countries[aggression.Defender].Name}.", Fx.One) : new("Tension", $"It stood at {Fx.Percent(tension)}.", Fx.One),
                        new("Bearable cost", $"{Fx.Percent(share)} of its own economy depended on that trade.", 4000),
                    ], causedBy: cause >= 0 ? [cause] : []);
                }
                else if (w.Sanctioning[c, r] && aggression is null && tension < 4000 && opinion >= 3000 && !w.Scenario.Politics.Sanctions.Exists(s => s.By == w.Countries[c].Def.Id && s.Against == w.Countries[r].Def.Id))
                {
                    w.Sanctioning[c, r] = false;
                    PoliticsSystem.Tell(w, EventKind.Sanctions, 1, $"{w.Countries[c].Name} lifts its sanctions on {w.Countries[r].Name}", [c, r], [new("Tension eased", $"It fell to {Fx.Percent(tension)}.", Fx.One)]);
                }
            }
        }
    }

    // ---- Ending a war -----------------------------------------------------------------------

    /// <summary>Why this country would accept an armistice today. Half of the scale is enough if the other side agrees.</summary>
    public static (int Willing, IReadOnlyList<EventCause> Reasons) PeaceMood(World w, War war, int country)
    {
        var c = w.Countries[country];
        bool attacker = war.AttackerSide.Contains(country);
        var enemies = (attacker ? war.DefenderSide : war.AttackerSide).Where(e => w.AtWar[country, e]).Select(e => w.Countries[e]).ToList();
        long quiet = (w.Tick - LastMoved(w, war)) / Day;
        var step = enemies.Select(e => e.NuclearStep).DefaultIfEmpty(NuclearStep.None).Max();
        int devastation = PoliticsSystem.Devastation(w, c), occupied = PoliticsSystem.Occupied(w, country);
        long lost = c.CasualtiesInWar, casualties = c.InitialPersonnel == 0 ? 0 : Math.Min(Fx.One, lost * Fx.One / c.InitialPersonnel);
        var goals = c.Def.Objectives.Where(o => o.Claim > 0).Select(o => w.Regions.First(r => r.Def.Id == o.Region)).ToList();
        // What it held before the war began is no achievement of this war.
        bool reached = attacker && goals.TrueForAll(r => w.Friendly(country, r.Controller)) && goals.Exists(r => w.LastControlTick[r.Index] >= war.StartTick);
        List<EventCause> reasons =
        [
            new("Public support failing", $"War support is {Fx.Percent(c.WarSupport)}.", Math.Max(0, 7000 - c.WarSupport) * 7 / 10),
            new("Losses", $"{Fx.Number(lost)} soldiers were lost, {Fx.Percent((int)casualties)} of the army.", (int)casualties),
            new("Poor prospects", $"Believed odds are {Fx.Times(c.PerceivedRatio)} to 1.", Math.Max(0, 8000 - c.PerceivedRatio) * 4 / 10),
            new("Nuclear danger", step >= NuclearStep.Battlefield ? "The enemy has used nuclear weapons." : "The enemy has threatened to use nuclear weapons.", step switch { NuclearStep.None => 0, NuclearStep.Threat => 2000, NuclearStep.Battlefield => 4500, _ => 8000 }),
            new("Devastation", $"{Fx.Percent(devastation)} of the country is destroyed.", devastation),
            new("Goals reached", "It holds what it went to war for.", reached ? 3500 : 0),
            new("Stalemate", $"Hardly any land has changed hands for {quiet} days.", (int)Math.Clamp((quiet - 20) * 60, 0, 3500)),
            new("Unrest at home", $"Stability is {Fx.Percent(c.Stability)}.", Math.Max(0, 4500 - c.Stability) * 7 / 10),
        ];
        long willing = reasons.Sum(r => (long)r.Weight) - occupied * 2L / 10 - c.Aggression * 2L / 10;
        return ((int)Math.Clamp(willing, 0, 30_000), CombatModel.Strongest(reasons.Where(r => r.Weight > 0), 4));
    }

    /// <summary>
    /// When the front last really moved: since then, less than a hundredth of the people in the countries at
    /// war have changed hands. A district lost here and there does not end a stalemate, however small the regions.
    /// </summary>
    private static long LastMoved(World w, War war)
    {
        bool Involved(int country) => war.AttackerSide.Contains(country) || war.DefenderSide.Contains(country);
        var land = w.Regions.Where(r => Involved(r.Owner) || Involved(r.Controller)).ToList();
        long people = land.Sum(r => (long)r.Def.Population), moved = 0;
        foreach (var r in land.Where(r => w.LastControlTick[r.Index] > war.StartTick).OrderByDescending(r => w.LastControlTick[r.Index]))
        {
            moved += r.Def.Population;
            if (moved * 100 >= people) return w.LastControlTick[r.Index];
        }
        return war.StartTick;
    }

    private static void ConsiderPeace(World w)
    {
        foreach (var war in w.OpenWars.ToArray())
        {
            if (w.Tick - war.StartTick < 3 * Day) continue;
            int[] Fighting(List<int> side, List<int> other) => [.. side.Where(x => other.Exists(y => w.AtWar[x, y]))];
            int[] first = Fighting(war.AttackerSide, war.DefenderSide), second = Fighting(war.DefenderSide, war.AttackerSide);
            if (first.Length == 0 || second.Length == 0) continue;
            // After nuclear weapons are used it takes days before anyone can agree on anything.
            if (first.Concat(second).Any(x => w.Countries[x].NuclearStep >= NuclearStep.Battlefield && w.Tick - w.Countries[x].NuclearTick < 3 * Day)) continue;
            var (a, whyA) = PeaceMood(w, war, first[0]);
            var (b, whyB) = PeaceMood(w, war, second[0]);
            // Two tired sides agree. So does a winner, if the loser is desperate enough.
            if (a >= 5000 && b >= 5000 || a >= 8000 && b >= 2500 || b >= 8000 && a >= 2500)
            {
                string x = w.Countries[first[0]].Name, y = w.Countries[second[0]].Name;
                List<EventCause> causes = [.. whyA.Take(2).Select(r => r with { Factor = $"{x}: {r.Factor.ToLowerInvariant()}" }), .. whyB.Take(2).Select(r => r with { Factor = $"{y}: {r.Factor.ToLowerInvariant()}" })];
                Armistice(w, war, first, second, $"{x} and {y} agree on an armistice", causes);
                continue;
            }
            foreach (int x in first.Skip(1).Concat(second.Skip(1)))
            {
                var (willing, why) = PeaceMood(w, war, x);
                if (willing < 8500) continue;
                bool attacker = war.AttackerSide.Contains(x);
                Armistice(w, war, [x], attacker ? second : first, $"{w.Countries[x].Name} leaves the war", why);
                int leader = attacker ? first[0] : second[0];
                w.Opinions[x, leader] = w.Opinions[leader, x] = Fx.Clamp(w.Opinions[x, leader] - 2000);
            }
        }
    }

    /// <summary>A year's truce between everyone on one side and everyone on the other.</summary>
    internal static void StopFighting(World w, IReadOnlyList<int> ours, IReadOnlyList<int> theirs)
    {
        foreach (int x in ours)
        {
            foreach (int y in theirs)
            {
                if (!w.AtWar[x, y]) continue;
                w.AtWar[x, y] = w.AtWar[y, x] = false;
                w.TruceUntil[x, y] = w.TruceUntil[y, x] = w.Tick + 365 * Day;
                w.Tensions[x, y] = w.Tensions[y, x] = 5000;
            }
        }
        w.CloseWars();
    }

    /// <summary>After an armistice, formations left behind the other side's lines are let through to their own.</summary>
    internal static void SendHome(World w, IEnumerable<int> countries)
    {
        foreach (int i in countries.Distinct().Order())
        {
            var c = w.Countries[i];
            bool fighting = w.IsAtWar(i);
            LogisticsSystem.UpdateReach(w, c);
            foreach (var f in w.Formations)
            {
                // A garrison that has always stood apart stays where it is.
                if (f.Destroyed || f.Country != i || c.SupplyReach[f.Location] > 0 || w.Regions[f.Location].Def.Id == f.Def.Region) continue;
                // Pockets in a war that goes on elsewhere stay pockets.
                if (fighting && (w.CanEnterFreely(i, f.Location) || w.AtWar[i, w.Regions[f.Location].Controller])) continue;
                int[] from = w.Regions[f.Location].Def.Center;
                long Distance(Region r) => (long)(r.Def.Center[0] - from[0]) * (r.Def.Center[0] - from[0]) + (long)(r.Def.Center[1] - from[1]) * (r.Def.Center[1] - from[1]);
                var home = w.Regions.Where(r => c.SupplyReach[r.Index] > 0 && w.CanEnterFreely(c.Index, r.Index)).OrderBy(Distance).ThenBy(r => r.Index).FirstOrDefault();
                if (home is null) continue;
                string left = w.Regions[f.Location].Name;
                f.Location = home.Index;
                Orders.Issue(w, f, OrderKind.Rest, -1, "Back from behind the armistice line.");
                w.Events.Add(new SimEvent
                {
                    Id = w.Events.NextId, Tick = w.Tick, Kind = EventKind.SupplyRecovered, Importance = 1, Headline = $"{f.Name} is let through to {home.Name}",
                    Countries = [c.Index], Regions = [home.Index], Formations = [f.Index],
                    Causes = [new("Armistice", $"It was cut off in {left} when the fighting stopped.", Fx.One)], Changes = [new(f.Def.ShortName, "Region", left, home.Name)],
                });
            }
        }
    }

    /// <summary>Stops the fighting where the armies stand. Everyone keeps what they hold.</summary>
    private static void Armistice(World w, War war, int[] ours, int[] theirs, string headline, IReadOnlyList<EventCause> causes)
    {
        StopFighting(w, ours, theirs);
        int held = w.Regions.Count(r => r.Owner != r.Controller && (ours.Contains(r.Owner) && theirs.Contains(r.Controller) || theirs.Contains(r.Owner) && ours.Contains(r.Controller)));
        PoliticsSystem.Tell(w, EventKind.PeaceMade, 3, headline, [.. ours, .. theirs], causes.Count > 0 ? causes : [new("Exhaustion", "Neither side saw a reason to go on.", Fx.One)],
            [new("Front", "Fighting", "At war", held == 0 ? "Armistice, with every region back in its owner's hands" : $"Armistice, with {held} regions under foreign control")], [war.StartEvent]);
        SendHome(w, [.. ours, .. theirs]);
    }

    /// <summary>An alliance that means nothing to a country any more, with partners it dislikes, is given up.</summary>
    private static void ConsiderLeaving(World w)
    {
        if (w.Tick / Day % 30 != 0) return;
        for (int i = 0; i < w.Scenario.Alliances.Count; i++)
        {
            foreach (var c in w.Countries)
            {
                if (!w.Member[i, c.Index] || c.AllianceCommitment >= 2500 || w.IsAtWar(c.Index)) continue;
                int[] others = [.. w.Countries.Where(o => o != c && w.Member[i, o.Index]).Select(o => o.Index)];
                if (others.Length == 0 || others.Sum(o => (long)w.Opinions[c.Index, o]) >= 4500L * others.Length) continue;
                Leave(w, i, c.Index, [new("Commitment gone", $"Commitment to the alliance was {Fx.Percent(c.AllianceCommitment)}.", Fx.One), new("Poor relations", "Its opinion of the other members had sunk.", 6000)]);
            }
        }
    }

    internal static void Leave(World w, int alliance, int country, IReadOnlyList<EventCause> causes)
    {
        var before = Enumerable.Range(0, w.Countries.Length).Where(o => w.Allied[country, o]).ToList();
        w.Member[alliance, country] = false;
        w.UpdateAllies();
        // Forces stationed in each other's countries may stay until they come to blows.
        foreach (int o in before.Where(o => !w.Allied[country, o])) w.Guests[country, o] = w.Guests[o, country] = true;
        string name = w.Scenario.Alliances[alliance].Name;
        PoliticsSystem.Tell(w, EventKind.AllianceDecision, 3, $"{w.Countries[country].Name} leaves {name}", [country, .. before], causes, [new(w.Countries[country].Name, name, "Member", "Not a member")]);
    }
}
