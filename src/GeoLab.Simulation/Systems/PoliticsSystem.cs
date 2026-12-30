using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Systems;

/// <summary>
/// What happens between and inside countries, once a day: the economy and public order, tension and
/// incidents, and calling up reservists. Decisions about war and peace are in <see cref="Diplomacy"/>.
/// Only scenarios with a politics section have any of this.
/// </summary>
public static class PoliticsSystem
{
    private const int UnrestBegins = 3500, UnrestEnds = 4500, GovernmentFalls = 2000;
    private const long Day = 24;

    private static readonly IncidentDef[] PlainIncidents =
    [
        new() { Text = "A patrol of {a} strays into {b}", Severity = 500, Weight = 30 },
        new() { Text = "Shots are fired at the border between {a} and {b}", Severity = 1200, Weight = 12 },
        new() { Text = "{a} expels envoys of {b}", Severity = 700, Weight = 20 },
        new() { Text = "{a} holds a show of force near {b}", Severity = 900, Weight = 15 },
        new() { Text = "People of {b} are killed in {a}", Severity = 1600, Weight = 5 },
    ];

    internal static void Daily(World w)
    {
        if (!w.HasPolitics) return;
        foreach (var c in w.Countries) HomeFront(w, c);
        MoveTensions(w);
        Incidents(w);
        foreach (var c in w.Countries) Mobilize(w, c);
        CallUp(w);
        Diplomacy.Daily(w);
    }

    // ---- Inside a country -------------------------------------------------------------------

    /// <summary>Share of the country's people who live under enemy control.</summary>
    public static int Occupied(World w, int country)
    {
        long lost = 0, all = 0;
        foreach (var r in w.Regions)
        {
            if (r.Owner != country) continue;
            all += r.Def.Population;
            if (r.Controller != country) lost += r.Def.Population;
        }
        return all == 0 ? 0 : Fx.Ratio(lost, Math.Max(all, w.Countries[country].Population));
    }

    /// <summary>Destruction of the whole country, on and off the map.</summary>
    public static int Devastation(World w, Country c)
    {
        if (c.Population == 0) return c.HomelandDevastation;
        long hurt = 0;
        foreach (var r in w.Regions) if (r.Owner == c.Index && r.Devastation > 0) hurt += Fx.Mul(r.Def.Population, r.Devastation);
        return Fx.Clamp(Fx.Ratio(hurt + Fx.Mul(c.Population - c.PeopleOnMap, c.HomelandDevastation), c.Population));
    }

    /// <summary>Share of the economy missing because trade is cut by war, sanctions or ruin.</summary>
    public static int TradeLost(World w, Country c)
    {
        long lost = 0;
        foreach (var (partner, share) in c.Partners)
        {
            int cut = w.Hostile(c.Index, partner) ? Fx.One
                : Math.Max(w.Sanctioning[c.Index, partner] || w.Sanctioning[partner, c.Index] ? 7000 : 0, Devastation(w, w.Countries[partner]));
            lost += Fx.Mul(share, cut);
        }
        return Fx.Clamp(lost, 0, 9000);
    }

    private static void HomeFront(World w, Country c)
    {
        int devastation = Devastation(w, c), occupied = Occupied(w, c.Index), trade = TradeLost(w, c);
        int cost = (int)Fx.Mul(c.Mobilization, w.Rules.MobilizationCost), disorder = Math.Max(0, 4000 - c.Stability) / 2;
        c.Economy = Fx.Toward(c.Economy, Fx.Clamp(Fx.One - trade - cost - disorder - devastation * 8 / 10), 300);

        bool war = w.IsAtWar(c.Index);
        c.WarSupport = war ? Fx.Clamp(c.WarSupport - 6 - (Fx.One - c.Economy) / 1000) : Fx.Toward(c.WarSupport, c.Def.WarSupport, 100);
        var burdens = new List<EventCause>
        {
            new("Economic hardship", $"The economy ran at {Fx.Percent(c.Economy)} of its normal output.", (Fx.One - c.Economy) * 6 / 10),
            new("Land under occupation", $"{Fx.Percent(occupied)} of the people lived under foreign control.", occupied / 2),
            new("Reservists away from home", $"{Fx.Percent(c.Mobilization)} of the reservists were called up.", c.Mobilization / 20),
            new("Unpopular war", $"War support was {Fx.Percent(c.WarSupport)}.", war ? Math.Max(0, 5000 - c.WarSupport) / 2 : 0),
            new("Devastation", $"{Fx.Percent(devastation)} of the country was destroyed.", devastation * 7 / 10),
        };
        c.Stability = Fx.Toward(c.Stability, Fx.Clamp(c.Def.Stability - burdens.Sum(b => (long)b.Weight)), 200);
        var why = CombatModel.Strongest(burdens.Where(b => b.Weight >= 200), 4);
        if (why.Count == 0) why.Add(new("Weak government", $"Even in normal times its stability is only {Fx.Percent(c.Def.Stability)}.", Fx.One));

        if (!c.Unrest && c.Stability < UnrestBegins)
        {
            c.Unrest = true;
            Tell(w, EventKind.Unrest, 2, $"Unrest spreads in {c.Name}", [c.Index], why, [new(c.Name, "Stability", $"Above {Fx.Percent(UnrestBegins)}", Fx.Percent(c.Stability))]);
        }
        else if (c.Unrest && c.Stability > UnrestEnds)
        {
            c.Unrest = false;
            Tell(w, EventKind.Unrest, 2, $"Order returns to {c.Name}", [c.Index], [new("Burdens eased", $"Stability recovered to {Fx.Percent(c.Stability)}.", Fx.One)]);
        }
        if (c.Stability < GovernmentFalls && (c.GovernmentSince < 0 || w.Tick - c.GovernmentSince > 90 * Day)) ReplaceGovernment(w, c, why);
    }

    private static void ReplaceGovernment(World w, Country c, List<EventCause> why)
    {
        int stability = c.Stability, boldness = c.Aggression, commitment = c.AllianceCommitment;
        c.GovernmentSince = w.Tick;
        c.Stability = 4000;
        c.Aggression = Fx.Clamp(c.Aggression + w.Random.Range(RandomStream.NewGovernment, w.Tick, c.Index, 0, -2500, 1500));
        c.AllianceCommitment = Fx.Clamp(c.AllianceCommitment - w.Random.Range(RandomStream.NewGovernment, w.Tick, c.Index, 1, 0, 3000));
        Tell(w, EventKind.GovernmentFell, 3, $"The government of {c.Name} falls", [c.Index], [new("Loss of control", $"Stability had sunk to {Fx.Percent(stability)}.", Fx.One), .. why],
            [new(c.Name, "Aggression", Fx.Percent(boldness), Fx.Percent(c.Aggression)), new(c.Name, "Alliance commitment", Fx.Percent(commitment), Fx.Percent(c.AllianceCommitment))]);
    }

    // ---- Between countries ------------------------------------------------------------------

    /// <summary>Raises the tension between two countries, and less so between their sworn allies.</summary>
    internal static void Strain(World w, int a, int b, int tension, int opinion, int because)
    {
        foreach (int x in w.Bloc(a))
        {
            foreach (int y in w.Bloc(b))
            {
                if (x == y || w.Allied[x, y]) continue;
                int share = x == a && y == b ? Fx.One : x == a || y == b ? 6000 : 4000;
                w.Tensions[x, y] = w.Tensions[y, x] = Fx.Clamp(w.Tensions[x, y] + Fx.Mul(tension, share));
                w.Opinions[x, y] = w.Opinions[y, x] = Fx.Clamp(w.Opinions[x, y] + Fx.Mul(opinion, share));
                if (because >= 0 && tension > 0) w.TensionEvent[x, y] = w.TensionEvent[y, x] = because;
            }
        }
    }

    private static void MoveTensions(World w)
    {
        int n = w.Countries.Length;
        for (int a = 0; a < n; a++)
        {
            for (int b = a + 1; b < n; b++)
            {
                int tension = w.Tensions[a, b], opinion = w.Opinions[a, b];
                if (w.AtWar[a, b]) (tension, opinion) = (Fx.One, Math.Min(opinion, 500));
                else
                {
                    if (tension == w.UsualTension[a, b] && opinion == w.UsualOpinion[a, b] && tension < 4000) continue;
                    tension = Fx.Toward(tension, w.UsualTension[a, b], w.Rules.TensionDecay);
                    opinion = Fx.Toward(opinion, w.UsualOpinion[a, b], 30);
                    // Armies being called up alarm a rival, whatever the reason. After an armistice both expect to stand down.
                    if (tension >= 4000 && !w.Allied[a, b] && !w.InTruce(a, b)) tension = Fx.Clamp(tension + Math.Max(w.Countries[a].Mobilization, w.Countries[b].Mobilization) / 125);
                }
                w.Tensions[a, b] = w.Tensions[b, a] = tension;
                w.Opinions[a, b] = w.Opinions[b, a] = opinion;
            }
        }
    }

    private static void Incidents(World w)
    {
        int n = w.Countries.Length;
        IReadOnlyList<IncidentDef> kinds = w.Scenario.Politics!.Incidents is { Count: > 0 } own ? own : PlainIncidents;
        for (int a = 0; a < n; a++)
        {
            for (int b = a + 1; b < n; b++)
            {
                if (w.Friction[a, b] == 0 || w.AtWar[a, b] || w.Allied[a, b]) continue;
                // Nerves make incidents more likely, and incidents fray nerves.
                long chance = w.Friction[a, b] * (5000L + w.Tensions[a, b]) * 100 / 3650;
                if (w.Random.Range(RandomStream.Incident, w.Tick, a, b, 0, 999_999) >= chance) continue;
                Happen(w, kinds, a, b);
            }
        }
    }

    private static void Happen(World w, IReadOnlyList<IncidentDef> kinds, int a, int b)
    {
        bool Fits(List<string> only, int country) => only.Count == 0 || only.Contains(w.Countries[country].Def.Id);
        var possible = new List<(IncidentDef Kind, int A, int B)>();
        foreach (var k in kinds)
        {
            if (Fits(k.OnlyA, a) && Fits(k.OnlyB, b)) possible.Add((k, a, b));
            if (Fits(k.OnlyA, b) && Fits(k.OnlyB, a)) possible.Add((k, b, a));
        }
        int total = possible.Sum(p => p.Kind.Weight);
        if (total == 0) return;
        int pick = w.Random.Range(RandomStream.IncidentKind, w.Tick, a, b, 0, total - 1);
        var (kind, first, second) = possible.First(p => (pick -= p.Kind.Weight) < 0);
        int severity = (int)Fx.Mul(kind.Severity, w.Random.Range(RandomStream.IncidentKind, w.Tick, b, a, 6000, 14_000));
        int before = w.Tensions[a, b];
        string text = kind.Text.Replace("{a}", w.Countries[first].Name, StringComparison.Ordinal).Replace("{b}", w.Countries[second].Name, StringComparison.Ordinal);
        int id = w.Events.NextId;
        Strain(w, a, b, severity, -severity / 10, id);
        Tell(w, EventKind.Incident, Math.Abs(severity) >= 1500 ? 3 : Math.Abs(severity) >= 700 ? 2 : 1, text, [first, second],
            [severity < 0 ? new("A willingness to talk", $"Tension between the two stood at {Fx.Percent(before)}, and both saw a use in lowering it.", Fx.One) : new("Uneasy neighbours", $"Tension between the two stood at {Fx.Percent(before)}. Incidents grow more likely as it rises.", Fx.One)],
            [new($"{w.Countries[a].Name} and {w.Countries[b].Name}", "Tension", Fx.Percent(before), Fx.Percent(w.Tensions[a, b]))]);
    }

    // ---- Calling up reservists --------------------------------------------------------------

    private static void Mobilize(World w, Country c)
    {
        int worst = -1, rivalArmies = 0;
        foreach (var o in w.Countries)
        {
            if (o == c || w.Allied[c.Index, o.Index]) continue;
            if (worst < 0 || w.Tensions[c.Index, o.Index] > w.Tensions[c.Index, worst]) worst = o.Index;
            if (w.Tensions[c.Index, o.Index] >= 4500) rivalArmies = Math.Max(rivalArmies, o.Mobilization);
        }
        int tension = worst < 0 ? 0 : w.Tensions[c.Index, worst];
        bool war = w.IsAtWar(c.Index);
        var goal = war || tension >= 7500 || tension >= 6000 && rivalArmies >= 7000 ? MobilizationGoal.Full
            : tension >= w.Rules.CrisisTension || tension >= 5000 && rivalArmies >= 3000 ? MobilizationGoal.Partial : MobilizationGoal.None;
        // Standing down waits until the danger has clearly passed.
        if (goal < c.MobilizationGoal && (tension >= 5000 || rivalArmies >= 6000)) goal = c.MobilizationGoal;
        if (goal != c.MobilizationGoal)
        {
            var causes = new List<EventCause>();
            if (war) causes.Add(new("War", $"{c.Name} was at war.", Fx.One));
            if (worst >= 0) causes.Add(new(goal > c.MobilizationGoal ? "Tension" : "Tension eased", $"Tension with {w.Countries[worst].Name} stood at {Fx.Percent(tension)}.", 8000));
            if (rivalArmies > 0 && goal > c.MobilizationGoal) causes.Add(new("Rivals calling up reservists", $"The furthest had reached {Fx.Percent(rivalArmies)}.", 7000));
            int prompt = worst < 0 ? -1 : w.TensionEvent[c.Index, worst];
            var before = c.MobilizationGoal;
            c.MobilizationGoal = goal;
            Tell(w, EventKind.Mobilization, goal == MobilizationGoal.Full ? 2 : 1,
                goal switch { MobilizationGoal.Full => $"{c.Name} orders full mobilization", MobilizationGoal.Partial when before == MobilizationGoal.None => $"{c.Name} calls up part of its reservists", _ => $"{c.Name} begins to stand down" },
                [c.Index], causes, [new(c.Name, "Mobilization ordered", Label(before), Label(goal))], prompt >= 0 && !war ? [prompt] : []);
        }
        int wanted = goal switch { MobilizationGoal.Full => Fx.One, MobilizationGoal.Partial => 4000, _ => 0 }, step = Math.Max(1, Fx.One / Math.Max(1, c.Def.MobilizationDays));
        c.Mobilization = c.Mobilization < wanted ? Math.Min(wanted, c.Mobilization + step) : Math.Max(wanted, c.Mobilization - Math.Max(1, step / 2));
    }

    public static string Label(MobilizationGoal goal) => goal switch { MobilizationGoal.Full => "Full", MobilizationGoal.Partial => "Partial", _ => "None" };

    /// <summary>Moves reservists into formations or back home, and keeps peacetime readiness where it belongs.</summary>
    private static void CallUp(World w)
    {
        foreach (var f in w.Formations)
        {
            if (f.Destroyed) continue;
            var c = w.Countries[f.Country];
            if (f.Def.PeacetimeManning < Fx.One)
            {
                int wanted = (int)Fx.Mul(f.Establishment(c.Mobilization) - f.Establishment(0), f.Def.Strength), change = wanted - f.CalledUp;
                // People lost in the meantime cannot go home, and never so many that nobody is left.
                change = Math.Max(change, Math.Min(0, Math.Min(f.Personnel, f.Establishment(0) / 2) - f.Personnel));
                // Replacements may have filled some places first.
                if (change > 0) change = Math.Min(change, Math.Max(0, f.Establishment(c.Mobilization) - f.Personnel));
                f.Personnel += change;
                f.CalledUp = wanted;
            }
            if (w.IsAtWar(f.Country)) continue;
            int ceiling = Ceiling(f, c);
            if (f.Readiness > ceiling) f.Readiness = Math.Max(ceiling, f.Readiness - 100);
        }
    }

    /// <summary>Readiness kept up while there is no war. Exercises and repairs raise it as reservists arrive.</summary>
    internal static int Ceiling(Formation f, Country c) => Fx.Lerp(f.Def.Readiness, Math.Max(f.Def.Readiness, 9500), c.Mobilization);

    internal static int Tell(World w, EventKind kind, int importance, string headline, int[] countries, IReadOnlyList<EventCause> causes, IReadOnlyList<StateChange>? changes = null, int[]? causedBy = null, int[]? regions = null) =>
        w.Events.Add(new SimEvent
        {
            Id = w.Events.NextId, Tick = w.Tick, Kind = kind, Importance = importance, Headline = headline,
            Countries = countries, Regions = regions ?? [], Causes = causes, Changes = changes ?? [], CausedBy = causedBy ?? [],
        });
}
