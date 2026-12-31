using System.Numerics;
using GeoLab.Engine.Graphics;
using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Systems;

namespace GeoLab.Game;

/// <summary>The panels about politics, the home front, air power and nuclear weapons.</summary>
internal sealed partial class Hud
{
    private (long Tick, long Revision) _judgedAt = Never;
    private BalanceOfPower? _balance;
    private readonly Dictionary<int, WarAssessment?> _closest = [];
    private readonly Dictionary<int, WarAssessment> _pairs = [];

    /// <summary>The leaderships' own calculations, worked out once an hour at most.</summary>
    private BalanceOfPower Balance
    {
        get
        {
            var now = (w.Tick, Lab.Revision);
            if (_balance is null || _judgedAt != now)
            {
                (_balance, _judgedAt) = (new BalanceOfPower(w), now);
                _closest.Clear();
                _pairs.Clear();
            }
            return _balance;
        }
    }

    // ---- The world --------------------------------------------------------------------------

    private void ShowWarsAndCrises()
    {
        if (w.Wars.Count + w.Crises.Count == 0) return;
        Heading("Wars and crises");
        foreach (var war in w.Wars) EventRow($"War, day {(w.Tick - war.StartTick) / 24 + 1}", $"{Names(Fighting(war.Attackers, war.Defenders))} against {Names(Fighting(war.Defenders, war.Attackers))}", war.StartEvent, CounterArt.Condition(0));
        foreach (var k in w.Crises) EventRow($"Crisis, tension {Fx.Percent(w.Tension(k.A, k.B))}", $"{w.Countries[k.A].Name} and {w.Countries[k.B].Name}", k.LastEvent, Look.Fair);
    }

    /// <summary>Those of one side who have not left the war.</summary>
    private int[] Fighting(IReadOnlyList<int> side, IReadOnlyList<int> other) => [.. side.Where(x => other.Any(y => w.Hostile(x, y)))];

    private string Names(IReadOnlyList<int> countries) => countries.Count <= 2 ? string.Join(" and ", countries.Select(c => w.Countries[c].Name)) : $"{w.Countries[countries[0]].Name} and {countries.Count - 1} more";

    private void EventRow(string label, string text, int id, Color color)
    {
        _c.Text(_t.Text, label, new(_x, _y), Small, color);
        _y += 17;
        foreach (string line in _t.Text.Wrap(text, Body, _width))
        {
            if (id >= 0 && ui.Link(new(_x, _y), line, Body, _t.Ink, _width)) Select(new Selection(SelectionKind.Event, id));
            else if (id < 0) _c.Text(_t.Text, line, new(_x, _y), Body, _t.Ink);
            _y += 20;
        }
        _y += 4;
    }

    // ---- One country ------------------------------------------------------------------------

    private void ShowPolitics(Country c)
    {
        var fighting = w.Wars.FirstOrDefault(k => (k.Attackers.Contains(c.Index) || k.Defenders.Contains(c.Index)) && w.IsAtWar(c.Index));
        if (fighting is null) ShowWhyPeaceHolds(c);
        else
        {
            var (willing, reasons) = Diplomacy.PeaceMood(w, fighting, c.Index);
            bool attacks = fighting.Attackers.Contains(c.Index);
            int leader = Fighting(attacks ? fighting.Attackers : fighting.Defenders, attacks ? fighting.Defenders : fighting.Attackers)[0];
            Heading("Would it make peace?");
            MeterRow("Willingness", Math.Min(Fx.One, willing), _t.Accent, leader == c.Index
                ? "It speaks for its side. The two leading countries agree on an armistice when both pass 50%, or when one is desperate and the other at least open to it."
                : $"{w.Countries[leader].Name} decides about an armistice for this side. {c.Name} leaves the war alone once it passes 85%.");
            foreach (var r in reasons) Weighed(r, _t.Accent);
        }

        Heading("Home front");
        MeterRow("Stability", c.Stability, CounterArt.Condition(c.Stability), "Public order. Below 35% unrest spreads, and below 20% the government falls.");
        MeterRow("Economy", c.Economy, CounterArt.Condition(c.Economy), "Output compared with undisturbed peace. Lost trade, mobilization, unrest and destruction reduce it.");
        MeterRow("Reservists called up", c.Mobilization, _t.Muted, $"Ordered: {PoliticsSystem.Label(c.MobilizationGoal).ToLowerInvariant()}. A full call-up takes {c.Def.MobilizationDays} days.");
        if (PoliticsSystem.TradeLost(w, c) is >= 100 and var lost) Row("Economy lost with trade", Fx.Percent(lost), CounterArt.Condition(3000));
        if (PoliticsSystem.Devastation(w, c) is > 0 and var ruined) Row("Country destroyed", Fx.Percent(ruined), CounterArt.Condition(0));
        if (c.CivilianDeaths > 0) Row("Civilians killed", c.CivilianDeaths.ToString("N0"), CounterArt.Condition(0));
        if (c.Unrest) Paragraph("There is unrest.", CounterArt.Condition(0));
        if (c.GovernmentSince >= 0) Row("Government since", w.Scenario.Start.AddHours(c.GovernmentSince).ToDisplay());

        ShowNuclear(c);
        ShowAirForce(c);
        ShowRelations(c);
    }

    private void ShowWhyPeaceHolds(Country c)
    {
        var balance = Balance;
        if (!_closest.TryGetValue(c.Index, out var a)) _closest[c.Index] = a = Diplomacy.Closest(w, balance, c.Index);
        if (a is null)
        {
            Heading("Why it stays at peace");
            Paragraph("None of its forces face a country it could attack.", _t.Muted);
            return;
        }
        string rival = w.Countries[a.Target].Name;
        Heading("Why it stays at peace");
        Paragraph($"If it went to war, it would be with {rival}. Its leaders weigh this every day.", _t.Muted);
        ShowAssessment(a);
    }

    /// <summary>Both sides of the scale, with the same numbers the leadership used.</summary>
    private void ShowAssessment(WarAssessment a)
    {
        Space(6);
        int pros = a.For.Sum(x => x.Weight), cons = a.Against.Sum(x => x.Weight);
        Scale("For war", pros, pros, cons, Look.Fair);
        foreach (var x in a.For.Where(x => x.Weight >= 100).Take(5)) Weighed(x, Look.Fair);
        Space(4);
        Scale("Against war", cons, pros, cons, CounterArt.Condition(Fx.One));
        foreach (var x in a.Against.Where(x => x.Weight >= 100).Take(6)) Weighed(x, CounterArt.Condition(Fx.One));
    }

    private void Scale(string label, int value, int pros, int cons, Color color)
    {
        _c.Text(_t.Strong, label, new(_x, _y), Body, color);
        ui.Meter(new Rect(_x + 110, _y + 6, _width - 164, 8), (float)value / Math.Max(1, Math.Max(pros, cons)), color);
        _c.Text(_t.Strong, (value / 100).ToString(), new(_x + _width, _y), Body, color, Align.Right);
        _y += 22;
    }

    private void Weighed(EventCause x, Color color)
    {
        float top = _y;
        // The name matters more than the small meter, which only repeats the number.
        if (_t.Text.Measure(x.Factor, Body) < _width - 110) ui.Meter(new Rect(_x + _width - 98, _y + 7, 60, 4), Math.Min(1, x.Weight / 9000f), color.WithAlpha(0.75f));
        _c.Text(_t.Text, _t.Text.Truncate(x.Factor, Body, _width - 40), new(_x + 8, _y), Body, _t.Ink);
        _c.Text(_t.Text, (x.Weight / 100).ToString(), new(_x + _width, _y), Small, _t.Muted, Align.Right);
        _y += 20;
        ui.Tooltip(new Rect(_x, top, _width, 20), x.Detail);
    }

    // ---- Relations --------------------------------------------------------------------------

    private void ShowRelations(Country c)
    {
        var alliances = Enumerable.Range(0, w.Scenario.Alliances.Count).Where(i => w.IsMember(i, c.Index)).Select(i => w.Scenario.Alliances[i].Name).ToList();
        Heading("Relations");
        Row("Alliances", alliances.Count == 0 ? "None" : string.Join(", ", alliances));
        _c.Text(_t.Text, "Opinion", new(_x + _width - 62, _y), Small, _t.Muted, Align.Right);
        _c.Text(_t.Text, "Tension", new(_x + _width, _y), Small, _t.Muted, Align.Right);
        _y += 18;
        foreach (var o in w.Countries.Where(o => o != c).OrderByDescending(o => w.Tension(c.Index, o.Index)).ThenBy(o => w.Opinion(c.Index, o.Index)).ThenBy(o => o.Index))
        {
            var row = new Rect(_x - 6, _y, _width + 12, 22);
            ui.RowGround(row);
            Dot(new(_x + 3, _y + 11), _countries[o.Index]);
            string note = w.Hostile(c.Index, o.Index) ? "at war" : w.Friendly(c.Index, o.Index) ? "ally" : w.Sanctions(c.Index, o.Index) || w.Sanctions(o.Index, c.Index) ? "sanctions" : w.InTruce(c.Index, o.Index) ? "armistice" : "";
            string name = _t.Text.Truncate(o.Name, Body, _width - 120 - _t.Text.Measure(note, 12));
            _c.Text(_t.Text, name, new(_x + 14, _y + 1), Body, _t.Ink);
            _c.Text(_t.Text, note, new(_x + 21 + _t.Text.Measure(name, Body), _y + 3), 12, note == "at war" ? CounterArt.Condition(0) : _t.Muted);
            int opinion = w.Opinion(c.Index, o.Index), tension = w.Tension(c.Index, o.Index);
            _c.Text(_t.Text, Fx.Percent(opinion), new(_x + _width - 62, _y + 1), Body, CounterArt.Condition(opinion), Align.Right);
            _c.Text(_t.Text, Fx.Percent(tension), new(_x + _width, _y + 1), Body, CounterArt.Condition(Fx.One - tension), Align.Right);
            if (ui.Clicks(row)) Select(new Selection(SelectionKind.Relation, c.Index * w.Countries.Length + o.Index));
            _y += 22;
        }
    }

    private void ShowRelation(int a, int b)
    {
        Country first = w.Countries[a], second = w.Countries[b];
        Title($"{first.Name} and {second.Name}", _countries[a], w.Hostile(a, b) ? "At war" : w.Friendly(a, b) ? "Allies" : w.InTruce(a, b) ? "Armistice" : "At peace");
        if (EditSection("relation", $"{first.Def.Id}/{second.Def.Id}")) return;
        CountryRow("Country", a);
        CountryRow("Country", b);
        MeterRow("Opinion", w.Opinion(a, b), CounterArt.Condition(w.Opinion(a, b)), "What each thinks of the other.");
        MeterRow("Tension", w.Tension(a, b), CounterArt.Condition(Fx.One - w.Tension(a, b)), $"A crisis begins at {Fx.Percent(w.Rules.CrisisTension)}.");
        foreach (var (x, y) in new[] { (first, second), (second, first) })
        {
            if (x.Partners.FirstOrDefault(p => p.Country == y.Index).Share is > 0 and var share) Row($"Share of {x.Def.Code}'s economy in this trade", $"{share / 100m:0.0}%");
            if (w.Sanctions(x.Index, y.Index)) Row("Sanctions", $"By {x.Name}", CounterArt.Condition(3000));
        }
        string[] treaties = [.. w.Promises(a, b).Select(i => w.Scenario.Politics!.Treaties[i].Name)];
        if (treaties.Length > 0) Heading("Promises not to attack");
        foreach (string t in treaties) Paragraph(t, _t.Ink);
        if (!w.Friendly(a, b) && !w.Hostile(a, b))
        {
            foreach (var (x, y) in new[] { (first, second), (second, first) })
            {
                var balance = Balance;
                int key = x.Index * w.Countries.Length + y.Index;
                if (!_pairs.TryGetValue(key, out var judged)) _pairs[key] = judged = Diplomacy.Assess(w, balance, x.Index, y.Index);
                Heading($"How {x.Name} weighs a war");
                ShowAssessment(judged);
            }
        }
        History(e => e.Countries.Contains(a) && e.Countries.Contains(b));
    }

    // ---- Nuclear weapons --------------------------------------------------------------------

    private void ShowNuclear(Country c)
    {
        if (c.Def.BattlefieldWeapons + c.Def.StrategicWeapons + c.BattlefieldWeapons + c.StrategicWeapons == 0) return;
        Heading("Nuclear weapons");
        Row("Against armies", c.BattlefieldWeapons.ToString("N0"));
        Row("Strategic", c.StrategicWeapons.ToString("N0"));
        Row("Escalation", NuclearSystem.Label(c.NuclearStep), c.NuclearStep == NuclearStep.None ? null : CounterArt.Condition(0));
        if (c.NuclearStep != NuclearStep.None && c.NuclearEvent >= 0) EventLink("Decided", c.NuclearEvent);
        if (!w.IsAtWar(c.Index)) return;
        var (pressure, restraint, reasons) = NuclearSystem.Weigh(w, c);
        MeterRow("Desperation", Math.Min(Fx.One, Fx.Ratio(pressure, Math.Max(1, restraint))), CounterArt.Condition(Fx.One - Math.Min(Fx.One, Fx.Ratio(pressure, Math.Max(1, restraint)))),
            "Compared with what holds its leaders back. They threaten at half, and use weapons against armies when it is full. An all-out attack takes far more, above all while the enemy could answer it.");
        foreach (var r in reasons) Weighed(r, CounterArt.Condition(0));
    }

    // ---- Air power --------------------------------------------------------------------------

    private void ShowAirForce(Country c)
    {
        var wings = w.Wings.Where(a => a.Country == c.Index).ToList();
        if (wings.Count == 0) return;
        Heading("Air force");
        Row("Aircraft", $"{wings.Sum(a => a.Aircraft):N0} of {wings.Sum(a => a.Def.Count):N0}");
        if (c.AircraftLost > 0) Row("Lost", c.AircraftLost.ToString("N0"));
        if (w.IsAtWar(c.Index)) MeterRow("Control of the air", c.AirControl, CounterArt.Condition(c.AirControl), "Its side's share of the fighter strength over its front.");
        foreach (var a in wings) WingRow(a);
    }

    private void WingRow(AirWing a)
    {
        string status = a.Destroyed ? "Lost" : a.Mission == AirMission.None ? $"{a.Aircraft} aircraft" : Mission(a.Mission);
        var lines = _t.Text.Wrap(a.Name, Body, _width - 38 - _t.Text.Measure(status, Small));
        float high = 8 + lines.Count * 18;
        var row = new Rect(_x - 6, _y, _width + 12, high);
        ui.RowGround(row);
        CounterArt.Plane(_c, new Vector2(_x + 9, _y + 13), 8, _countries[a.Country].WithAlpha(a.Destroyed ? 0.4f : 1));
        for (int i = 0; i < lines.Count; i++) _c.Text(_t.Text, lines[i], new(_x + 26, _y + 4 + i * 18), Body, _t.Ink);
        _c.Text(_t.Text, status, new(_x + _width, _y + 5), Small, _t.Muted, Align.Right);
        if (ui.Clicks(row)) Select(new Selection(SelectionKind.Wing, a.Index), center: true);
        _y += high;
    }

    private void ShowWing(AirWing a)
    {
        Title(a.Name, _countries[a.Country], $"{a.Type.Name}, {w.Countries[a.Country].Name}");
        if (a.Destroyed)
        {
            Paragraph("This wing no longer exists.", CounterArt.Condition(0));
            History(e => e.Kind is EventKind.WingLost && About(e, a));
            return;
        }
        if (EditSection("wing", a.Def.Id)) return;
        CountryRow("Country", a.Country);
        RegionRow("Base", a.Base);
        if (a.Def.Note.Length > 0) Paragraph(a.Def.Note, _t.Muted);
        Space(6);
        Row("Mission", a.Mission == AirMission.None ? "On the ground" : Mission(a.Mission));
        if (a.Target >= 0) RegionRow("Target", a.Target);
        Heading("Condition");
        Row("Aircraft", $"{a.Aircraft} of {a.Def.Count}");
        MeterRow("Readiness", a.Readiness, CounterArt.Condition(a.Readiness), "Share of the aircraft able to fly.");
        Row("Range", $"{a.Type.RangeKm:N0} km");
        MeterRow("In air combat", Math.Min(Fx.One, a.Type.AirCombat * 100), _t.Muted, "Compared with the best type of its time.");
        MeterRow("Against the ground", Math.Min(Fx.One, a.Type.GroundAttack * 100), _t.Muted);
        History(e => e.Kind is EventKind.WingMoved && About(e, a));
    }

    private static bool About(SimEvent e, AirWing a) => e.Countries.Contains(a.Country) && e.Headline.StartsWith($"{a.Name} {(e.Kind == EventKind.WingMoved ? "escapes" : "is ")}", StringComparison.Ordinal);

    private static string Mission(AirMission m) => m switch
    {
        AirMission.Patrol => "Controlling the air",
        AirMission.Support => "Supporting a battle",
        AirMission.Interdiction => "Hitting the rear",
        AirMission.BaseStrike => "Attacking a base",
        _ => "On the ground",
    };

    // ---- Changing politics ------------------------------------------------------------------

    private void EditMemberships(Country c)
    {
        if (!w.HasPolitics || w.Scenario.Alliances.Count == 0) return;
        Heading("Alliances");
        for (int i = 0; i < w.Scenario.Alliances.Count; i++)
        {
            string name = w.Scenario.Alliances[i].Name;
            bool member = w.IsMember(i, c.Index);
            _c.Text(_t.Text, _t.Text.Truncate(name, Body, _width - 116), new(_x, _y + 4), Body, _t.Ink);
            if (ui.Button(new Rect(_x + _width - 104, _y, 104, 26), member ? "Leave" : "Join", size: Small)) Change("membership", $"{c.Def.Id}/{name}", "member", member ? 0 : 1);
            _y += 32;
        }
    }

    private void EditRelation(string id)
    {
        int cut = id.IndexOf('/', StringComparison.Ordinal);
        string a = id[..cut], b = id[(cut + 1)..];
        foreach (var field in Simulation.Interventions.FieldsOf(w, "relation"))
        {
            if (field.Max > 1)
            {
                EditField(field, id);
                continue;
            }
            // Sanctions have a direction. War does not matter to allies.
            string[] targets = field.Name == "war" ? [id] : [$"{a}/{b}", $"{b}/{a}"];
            foreach (string target in targets)
            {
                bool on = Simulation.Interventions.Read(w, "relation", target, field.Name) == 1;
                string who = w.Countries.First(c => c.Def.Id == target[..target.IndexOf('/', StringComparison.Ordinal)]).Name;
                _c.Text(_t.Text, _t.Text.Truncate(field.Name == "war" ? on ? "They are at war" : "They are at peace" : $"Sanctions by {who}", Body, _width - 116), new(_x, _y + 4), Body, _t.Ink);
                string label = field.Name == "war" ? on ? "Make peace" : "Start a war" : on ? "Lift" : "Impose";
                if (ui.Button(new Rect(_x + _width - 104, _y, 104, 26), label, size: Small)) Change("relation", target, field.Name, on ? 0 : 1);
                _y += 32;
            }
        }
    }
}
