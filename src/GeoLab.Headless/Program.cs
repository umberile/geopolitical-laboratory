using GeoLab.Simulation.Systems;
using System.Diagnostics;
using System.Globalization;
using GeoLab.Simulation;
using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

const string usage = """
    Runs Geopolitical Laboratory without a window.

      geolab-headless run     <scenario.json> [--seed N] [--days N | --hours N] [--importance 1-3] [--why] [--forces]
      geolab-headless verify  <scenario.json> [--seed N] [--days N]
      geolab-headless check   <save.geolab>
      geolab-headless sweep   <scenario.json> [--seed N] [--days N] [--runs N]
      geolab-headless measure <scenario.json> [--seed N] [--days N]
      geolab-headless measure generated [--regions N] [--countries N] [--formations N] [--wars N] [--days N]

    run     prints the event history and the final situation
    verify  runs the same experiment three times, saving and reloading one, and compares every hour
    check   simulates every timeline in a save again from the start and compares the results
    sweep   repeats the experiment with consecutive seeds and counts the outcomes
    measure times every system, for a scenario or for a generated world of any size
    """;

if (args.Length < 2 || args[0] is not ("run" or "verify" or "sweep" or "check" or "measure"))
{
    Console.Error.WriteLine(usage);
    return 2;
}

try
{
    if (args[0] == "check") return Check(args[1]);
    var options = Options.Parse(args.AsSpan(2));
    if (args[0] == "measure" && args[1] == "generated") return Measure(StressWorld.Build(options.Regions, options.Countries, options.Formations, options.Wars, options.Seed), options);
    var scenario = ScenarioLoader.LoadFile(args[1]);
    return args[0] switch
    {
        "run" => Run(scenario, options),
        "verify" => Verify(scenario, options),
        "measure" => Measure(scenario, options),
        _ => Sweep(scenario, options),
    };
}
catch (Exception e) when (e is ScenarioException or SaveException or IOException or ArgumentException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

static int Run(ScenarioFile scenario, Options o)
{
    var sim = new Simulator(scenario, o.Seed);
    var clock = Stopwatch.StartNew();
    // Hours let a run stop exactly where a player's log says it was, to compare the state.
    sim.Run(o.Hours > 0 ? o.Hours : o.Days * 24);
    clock.Stop();
    var w = sim.World;
    foreach (var e in w.Events.All.Where(e => e.Importance >= o.Importance))
    {
        Console.WriteLine($"{scenario.Start.AddHours(e.Tick).ToString().Replace('T', ' ')}  #{e.Id,-4} {e.Headline}");
        if (!o.Why) continue;
        foreach (var c in e.Causes) Console.WriteLine($"                      because  {c.Factor}: {c.Detail}");
        foreach (var c in e.Changes) Console.WriteLine($"                      result   {c.Entity}, {c.Property}: {c.From} -> {c.To}");
        if (e.CausedBy.Count > 0) Console.WriteLine($"                      follows  {string.Join(", ", e.CausedBy.Select(i => "#" + i))}");
    }
    Console.WriteLine();
    Console.WriteLine($"{scenario.Name} after {(o.Hours > 0 ? $"{o.Hours} hours" : $"{o.Days} days")}, seed {o.Seed}");
    Console.WriteLine($"{"",-10}{"Regions",8}{"Formations",12}{"Losses",10}{"Support",9}{string.Concat(scenario.Supplies.Select(s => $"{s.Name + " t",14}"))}  Stance");
    foreach (var c in w.Countries)
    {
        int regions = w.Regions.Count(r => r.Controller == c.Index);
        int formations = w.Formations.Count(f => f.Country == c.Index && !f.Destroyed);
        Console.WriteLine($"{c.Name,-10}{regions,8}{formations,12}{c.Casualties,10:N0}{Fx.Percent(c.WarSupport),9}{string.Concat(c.Supplies.Select(s => $"{s / 1000,14:N0}"))}  {c.Stance}");
    }
    if (w.HasPolitics) Politics(w);
    if (o.Forces)
    {
        Console.WriteLine();
        foreach (var f in w.Formations.Where(f => !f.Destroyed))
        {
            Console.WriteLine($"{w.Countries[f.Country].Def.Code} {f.Def.ShortName,-7}{w.Regions[f.Location].Name,-18}org {Fx.Percent(f.Organization),4}  men {Fx.Percent(f.Manning),4}  {f.Supply,-9}{f.Order.Kind,-8}{f.Order.Reason}");
        }
    }
    Console.WriteLine($"State {sim.StateHash():X16}. {w.Tick:N0} hours simulated in {clock.ElapsedMilliseconds} ms.");
    return 0;
}

/// <summary>The state of each country at home, and what its leadership weighs if it is still at peace.</summary>
static void Politics(World w)
{
    Console.WriteLine();
    Console.WriteLine($"{"",-16}{"Stability",10}{"Economy",9}{"Called up",11}{"Aircraft",10}{"Civilians",12}  Closest to war");
    var balance = new BalanceOfPower(w);
    foreach (var c in w.Countries)
    {
        string closest = "fighting";
        if (!w.IsAtWar(c.Index))
        {
            closest = Diplomacy.Closest(w, balance, c.Index) is not { } a ? "nobody within reach"
                : $"{w.Countries[a.Target].Name}: {a.Balance / 100} ({string.Join(", ", a.For.Take(3).Select(x => $"{x.Factor} +{x.Weight / 100}"))}; {string.Join(", ", a.Against.Take(3).Select(x => $"{x.Factor} -{x.Weight / 100}"))})";
        }
        Console.WriteLine($"{c.Name,-16}{Fx.Percent(c.Stability),10}{Fx.Percent(c.Economy),9}{Fx.Percent(c.Mobilization),11}{w.Wings.Where(a => a.Country == c.Index).Sum(a => a.Aircraft),10}{c.CivilianDeaths,12:N0}  {closest}");
    }
}

static int Verify(ScenarioFile scenario, Options o)
{
    var first = new Simulator(scenario, o.Seed);
    var second = new Simulator(scenario, o.Seed);
    var saved = new Experiment(scenario, o.Seed);
    int saves = 0;
    for (long hour = 0; hour <= o.Days * 24; hour++)
    {
        ulong expected = first.StateHash();
        if (expected != second.StateHash() || expected != saved.Simulator.StateHash())
        {
            Console.WriteLine($"DIFFERENT at hour {hour}{(expected == second.StateHash() ? ", after saving and reloading" : "")}.");
            return 1;
        }
        if (hour == o.Days * 24) break;
        // An uneven interval, so that saves fall on every hour of the day.
        if (hour % 61 == 0)
        {
            saved = SaveFile.Decode(SaveFile.Encode(saved));
            saves++;
        }
        first.Step();
        second.Step();
        saved.Step();
    }
    Console.WriteLine($"Identical for {o.Days * 24:N0} hours, including a run saved and reloaded {saves} times. Final state {first.StateHash():X16}.");
    return 0;
}

/// <summary>Simulates every timeline in a save again from its first hour and compares the result.</summary>
static int Check(string path)
{
    var experiment = SaveFile.Read(path);
    int bad = 0;
    foreach (var t in experiment.Timelines)
    {
        var again = Simulator.Replay(experiment.Scenario, t.Seed, t.Interventions, t.End);
        bool same = again.StateHash() == experiment.Visit(t, t.End).StateHash();
        if (!same) bad++;
        Console.WriteLine($"{(same ? "Matches  " : "DIFFERENT")}  {t.Name}: {t.End:N0} hours, seed {t.Seed}, {t.Interventions.Count} changes, state {again.StateHash():X16}");
    }
    return bad == 0 ? 0 : 1;
}

static int Sweep(ScenarioFile scenario, Options o)
{
    var results = new Simulator[o.Runs];
    Parallel.For(0, o.Runs, i =>
    {
        results[i] = new Simulator(scenario, o.Seed + (ulong)i);
        results[i].Run(o.Days * 24);
    });
    Console.WriteLine($"{o.Runs} runs of {o.Days} days, seeds {o.Seed} to {o.Seed + (ulong)o.Runs - 1}");
    Console.WriteLine("These are frequencies in this model, not probabilities of real events.");
    Console.WriteLine();
    Console.WriteLine($"{"",-10}{"Regions held: low",18}{"median",8}{"high",6}{"Homeland lost",15}{"Median losses",15}{"Capital lost",14}");
    for (int c = 0; c < scenario.Countries.Count; c++)
    {
        var held = results.Select(s => s.World.Regions.Count(r => r.Controller == c)).Order().ToArray();
        // Weighed by where people live if the scenario says so, and by regions otherwise.
        bool peopled = scenario.Regions.Exists(d => d.Population > 0);
        var occupied = results.Select(s =>
        {
            var own = s.World.Regions.Where(r => r.Owner == c).ToList();
            long Weight(IEnumerable<Region> regions) => regions.Sum(r => peopled ? r.Def.Population : 1L);
            return own.Count == 0 ? 0 : Weight(own.Where(r => r.Controller != c && !s.World.Friendly(c, r.Controller))) * 100 / Math.Max(1, Weight(own));
        }).Order().ToArray();
        var losses = results.Select(s => s.World.Countries[c].Casualties).Order().ToArray();
        int fallen = results.Count(s => s.World.Regions.Any(r => r.Def.Capital && r.Owner == c && r.Controller != c));
        Console.WriteLine($"{scenario.Countries[c].Name,-10}{held[0],18}{held[o.Runs / 2],8}{held[^1],6}{occupied[o.Runs / 2] + "%",15}{losses[o.Runs / 2],15:N0}{$"{fallen}/{o.Runs}",14}");
    }
    if (scenario.Politics is not null)
    {
        int Having(EventKind kind) => results.Count(s => s.World.Events.All.Any(e => e.Kind == kind));
        Console.WriteLine();
        Console.WriteLine($"War in {Having(EventKind.WarBegan)}/{o.Runs} runs, a crisis in {Having(EventKind.CrisisBegan)}, peace made in {Having(EventKind.PeaceMade)}, nuclear weapons used in {Having(EventKind.NuclearStrike)}, all-out attack in {results.Count(s => s.World.Events.All.Any(e => e.Kind == EventKind.NuclearStrike && e.Changes.Any(x => x.To == NuclearSystem.Label(NuclearStep.AllOut))))}, a government fell in {Having(EventKind.GovernmentFell)}.");
        ulong[] wars = [.. results.Where(s => s.World.Events.All.Any(e => e.Kind == EventKind.WarBegan)).Select(s => s.World.Seed)];
        if (wars.Length > 0) Console.WriteLine($"Seeds with a war: {string.Join(", ", wars.Take(30))}{(wars.Length > 30 ? ", ..." : "")}");
        long peak = results.Max(s => s.World.Countries.Max(a => s.World.Countries.Max(b => (long)s.World.Tension(a.Index, b.Index))));
        Console.WriteLine($"Highest tension at the end of any run: {peak / 100}%.");
    }
    var kinds = results.SelectMany(s => s.World.Events.All).GroupBy(e => e.Kind).OrderBy(g => g.Key);
    Console.WriteLine();
    foreach (var kind in kinds)
    {
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{kind.Key,-20}{(double)kind.Count() / o.Runs,8:F1} per run"));
    }
    Console.WriteLine($"{results.Select(s => s.StateHash()).Distinct().Count()} distinct outcomes.");
    return 0;
}

/// <summary>Reports where the time goes, and what remembering and saving a world of this size costs.</summary>
static int Measure(ScenarioFile scenario, Options o)
{
    var clock = Stopwatch.StartNew();
    var sim = new Simulator(scenario, o.Seed);
    var w = sim.World;
    Console.WriteLine($"{scenario.Name}: {w.Regions.Length:N0} regions, {w.Countries.Length:N0} countries, {w.Formations.Length:N0} formations, {scenario.Wars.Count:N0} wars. Built in {clock.ElapsedMilliseconds:N0} ms.");
    var spent = new Dictionary<string, long>();
    string stage = "";
    long since = 0, slowest = 0;
    sim.Entering = next =>
    {
        long now = Stopwatch.GetTimestamp();
        if (stage != "") spent[stage] = spent.GetValueOrDefault(stage) + now - since;
        (stage, since) = (next, now);
    };
    clock.Restart();
    for (int hour = 0; hour < o.Days * 24; hour++)
    {
        long before = Stopwatch.GetTimestamp();
        sim.Step();
        slowest = Math.Max(slowest, Stopwatch.GetTimestamp() - before);
    }
    double total = clock.Elapsed.TotalMilliseconds;
    foreach (var (name, ticks) in spent.OrderByDescending(p => p.Value)) Console.WriteLine($"  {name,-16}{Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds,10:N0} ms");
    Console.WriteLine($"{o.Days} days took {total:N0} ms: {total / o.Days / 24:F2} ms an hour on average, {Stopwatch.GetElapsedTime(0, slowest).TotalMilliseconds:F1} ms at most. A year would take {total / o.Days * 365 / 1000:N1} s.");
    clock.Restart();
    var checkpoint = sim.Capture();
    double capture = clock.Elapsed.TotalMilliseconds;
    clock.Restart();
    sim.Restore(checkpoint, [.. w.Events.All], []);
    Console.WriteLine($"Remembering an hour takes {capture:F1} ms and {checkpoint.Size / 1024:N0} KB, returning to it {clock.Elapsed.TotalMilliseconds:F1} ms. {w.Events.All.Count:N0} events, {w.Regions.Count(r => r.Controller != r.Owner):N0} regions occupied. State {sim.StateHash():X16}.");
    return 0;
}

internal sealed record Options(ulong Seed, int Days, int Runs, int Importance, bool Why, bool Forces, int Regions = 3000, int Countries = 200, int Formations = 1500, int Wars = 12, int Hours = 0)
{
    public static Options Parse(ReadOnlySpan<string> args)
    {
        var o = new Options(1, 30, 20, 2, false, false);
        for (int i = 0; i < args.Length; i++)
        {
            string name = args[i];
            if (name == "--why")
            {
                o = o with { Why = true };
                continue;
            }
            if (name == "--forces")
            {
                o = o with { Forces = true };
                continue;
            }
            if (i + 1 >= args.Length || !ulong.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong value))
            {
                throw new ArgumentException($"{name} needs a whole number.");
            }
            i++;
            o = name switch
            {
                "--seed" => o with { Seed = value },
                "--days" when value is >= 1 and <= 36_500 => o with { Days = (int)value },
                "--hours" when value is >= 1 and <= 876_000 => o with { Hours = (int)value },
                "--runs" when value is >= 1 and <= 100_000 => o with { Runs = (int)value },
                "--importance" when value is >= 1 and <= 3 => o with { Importance = (int)value },
                "--regions" when value is >= 4 and <= 20_000 => o with { Regions = (int)value },
                "--countries" when value is >= 2 and <= 1000 => o with { Countries = (int)value },
                "--formations" when value is <= 20_000 => o with { Formations = (int)value },
                "--wars" when value is <= 1000 => o with { Wars = (int)value },
                "--days" or "--hours" or "--runs" or "--importance" or "--regions" or "--countries" or "--formations" or "--wars" => throw new ArgumentException($"{name} {value} is out of range."),
                _ => throw new ArgumentException($"Unknown option {name}."),
            };
        }
        return o;
    }
}
