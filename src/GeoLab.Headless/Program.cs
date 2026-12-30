using System.Diagnostics;
using System.Globalization;
using GeoLab.Simulation;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Timelines;

const string usage = """
    Runs Geopolitical Laboratory without a window.

      geolab-headless run     <scenario.json> [--seed N] [--days N] [--importance 1-3] [--why] [--forces]
      geolab-headless verify  <scenario.json> [--seed N] [--days N]
      geolab-headless check   <save.geolab>
      geolab-headless sweep   <scenario.json> [--seed N] [--days N] [--runs N]

    run     prints the event history and the final situation
    verify  runs the same experiment three times, saving and reloading one, and compares every hour
    check   simulates every timeline in a save again from the start and compares the results
    sweep   repeats the experiment with consecutive seeds and counts the outcomes
    """;

if (args.Length < 2 || args[0] is not ("run" or "verify" or "sweep" or "check"))
{
    Console.Error.WriteLine(usage);
    return 2;
}

try
{
    if (args[0] == "check") return Check(args[1]);
    var options = Options.Parse(args.AsSpan(2));
    var scenario = ScenarioLoader.LoadFile(args[1]);
    return args[0] switch
    {
        "run" => Run(scenario, options),
        "verify" => Verify(scenario, options),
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
    sim.Run(o.Days * 24);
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
    Console.WriteLine($"{scenario.Name} after {o.Days} days, seed {o.Seed}");
    Console.WriteLine($"{"",-10}{"Regions",8}{"Formations",12}{"Losses",10}{"Support",9}{"Fuel t",10}{"Ammo t",10}  Stance");
    foreach (var c in w.Countries)
    {
        int regions = w.Regions.Count(r => r.Controller == c.Index);
        int formations = w.Formations.Count(f => f.Country == c.Index && !f.Destroyed);
        Console.WriteLine($"{c.Name,-10}{regions,8}{formations,12}{c.Casualties,10:N0}{Fx.Percent(c.WarSupport),9}{c.Fuel / 1000,10:N0}{c.Ammo / 1000,10:N0}  {c.Stance}");
    }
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
    Console.WriteLine($"{"",-10}{"Regions held: low",18}{"median",8}{"high",6}{"Median losses",15}{"Capital lost",14}");
    for (int c = 0; c < scenario.Countries.Count; c++)
    {
        var held = results.Select(s => s.World.Regions.Count(r => r.Controller == c)).Order().ToArray();
        var losses = results.Select(s => s.World.Countries[c].Casualties).Order().ToArray();
        int fallen = results.Count(s => s.World.Regions.Any(r => r.Def.Capital && r.Owner == c && r.Controller != c));
        Console.WriteLine($"{scenario.Countries[c].Name,-10}{held[0],18}{held[o.Runs / 2],8}{held[^1],6}{losses[o.Runs / 2],15:N0}{$"{fallen}/{o.Runs}",14}");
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

internal sealed record Options(ulong Seed, int Days, int Runs, int Importance, bool Why, bool Forces)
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
                "--runs" when value is >= 1 and <= 100_000 => o with { Runs = (int)value },
                "--importance" when value is >= 1 and <= 3 => o with { Importance = (int)value },
                "--days" or "--runs" or "--importance" => throw new ArgumentException($"{name} {value} is out of range."),
                _ => throw new ArgumentException($"Unknown option {name}."),
            };
        }
        return o;
    }
}
