using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;

namespace GeoLab.Simulation.Tests;

/// <summary>The 1985 scenarios as they are shipped.</summary>
public class CentralEuropeTests
{
    private static ScenarioFile Load(string name) => ScenarioLoader.LoadFile(Path.Combine(AppContext.BaseDirectory, "scenarios", name + ".json"));

    [Theory]
    [InlineData("1985-peace")]
    [InlineData("1985-war")]
    public void TheTheaterHasTheSizeItPromises(string name)
    {
        var s = Load(name);
        Assert.InRange(s.Regions.Count, 220, 280);
        Assert.True(s.Formations.Count >= 100);
        Assert.Equal(13, s.Countries.Count);
        Assert.NotEmpty(s.Sources);
        // Every formation says which of its numbers are estimates.
        Assert.All(s.Formations, f => Assert.Contains("estimate", f.Note));
        // Every region can be reached from every other.
        var reached = new HashSet<string> { s.Regions[0].Id };
        while (s.Connections.Count(c => reached.Contains(c.A) != reached.Contains(c.B) && reached.Add(reached.Contains(c.A) ? c.B : c.A)) > 0) { }
        Assert.Equal(s.Regions.Count, reached.Count);
    }

    /// <summary>The names on the map are drawn at the centers, and roads are measured between them.</summary>
    [Fact]
    public void EveryRegionContainsItsOwnCenter() =>
        Assert.All(Load("1985-peace").Regions, r => Assert.True(Inside(r.Center[0], r.Center[1], r.Polygon), r.Id));

    [Fact]
    public void BothEntriesDescribeTheSameWorld()
    {
        ScenarioFile peace = Load("1985-peace"), war = Load("1985-war");
        Assert.Empty(peace.Wars);
        Assert.Single(war.Wars);
        Assert.Equal(peace.Formations.Select(f => (f.Id, f.Region, f.Template)), war.Formations.Select(f => (f.Id, f.Region, f.Template)));
        Assert.Equal(peace.Regions.Select(r => (r.Id, r.Owner)), war.Regions.Select(r => (r.Id, r.Owner)));
    }

    /// <summary>Peace is not switched on anywhere. It lasts because every leader who could attack finds more against it than for it.</summary>
    [Fact]
    public void PeaceLastsForReasonsThatCanBeRead()
    {
        var peace = Load("1985-peace");
        var years = Enumerable.Range(1, 8).AsParallel().Select(seed =>
        {
            var sim = new Simulator(peace, (ulong)seed);
            sim.Run(365 * 24);
            return sim.World;
        }).ToList();
        // War is possible in any one year, so only a clear majority must stay at peace.
        var quiet = years.Where(w => w.Events.All.All(e => e.Kind != EventKind.WarBegan)).ToList();
        Assert.InRange(quiet.Count, 6, 8);
        Assert.All(years, w => Assert.Contains(w.Events.All, e => e.Kind == EventKind.Incident));
        foreach (var w in quiet)
        {
            Assert.All(w.Regions, r => Assert.Equal(r.Owner, r.Controller));
            var balance = new BalanceOfPower(w);
            var tempted = w.Countries.Select(c => Diplomacy.Closest(w, balance, c.Index)).OfType<WarAssessment>().ToList();
            Assert.NotEmpty(tempted);
            Assert.All(tempted, a =>
            {
                Assert.True(a.Balance < 0);
                Assert.True(a.Against.Count >= 2);
                Assert.All(a.Against.Concat(a.For), r => Assert.False(string.IsNullOrWhiteSpace(r.Detail)));
            });
        }
    }

    /// <summary>The same world with the fears that hold it back removed does not stay at peace.</summary>
    [Fact]
    public void WithoutThoseReasonsPeaceBreaks()
    {
        var bold = Load("1985-peace");
        bold = bold with
        {
            Countries = [.. bold.Countries.Select(c => c with { BattlefieldWeapons = 0, StrategicWeapons = 0, Aggression = 10_000 })],
            Politics = bold.Politics! with { Treaties = [], Relations = [.. bold.Politics.Relations.Select(r => r.Opinion < 5000 ? r with { Opinion = 500, Tension = 9000 } : r)] },
        };
        var sim = new Simulator(bold, 1);
        for (int day = 0; day < 365 && sim.World.Wars.Count == 0; day++) sim.Run(24);
        Assert.NotEmpty(sim.World.Wars);
    }

    [Fact]
    public void EveryCountryHasAnEconomyAPopulationAndAUsefulRelationToTheOthers()
    {
        var s = Load("1985-peace");
        Assert.All(s.Countries, c => Assert.True(c.Economy > 0 && c.Population > 0 && c.Stability > 0, c.Id));
        Assert.Equal(s.Countries.Count * (s.Countries.Count - 1) / 2, s.Politics!.Relations.Count);
        Assert.All(s.Countries, c => Assert.Contains(s.Politics.Trade, t => t.From == c.Id || t.To == c.Id));
        Assert.True(s.AirWings.Count >= 90);
        Assert.All(s.AirWings, a => Assert.False(string.IsNullOrWhiteSpace(a.Note)));
    }

    [Fact]
    public void AnAttackOnOneAllyIsAWarWithAll()
    {
        var w = new Simulator(Load("1985-war"), 1).World;
        int Id(string id) => w.Countries.Single(c => c.Def.Id == id).Index;
        foreach (string west in new[] { "frg", "usa", "gbr", "can", "fra", "bel", "nld", "lux", "dnk" })
            foreach (string east in new[] { "ussr", "gdr", "pol", "csk" })
                Assert.True(w.Hostile(Id(west), Id(east)), $"{west} and {east}");
    }

    /// <summary>Nothing decides the war in advance, so different seeds must end with different maps.</summary>
    [Fact]
    public void TheWarHasNoFixedEnding()
    {
        var war = Load("1985-war");
        var maps = Enumerable.Range(1, 4).AsParallel().Select(seed =>
        {
            var sim = new Simulator(war, (ulong)seed);
            sim.Run(60 * 24);
            Assert.Contains(sim.World.Events.All, e => e.Kind == EventKind.BattleBegan);
            return string.Join(',', sim.World.Regions.Select(r => r.Controller));
        }).ToList();
        Assert.Equal(4, maps.Distinct().Count());
    }

    [Fact]
    public void AMonthOfWarDrainsTheStocks()
    {
        var sim = new Simulator(Load("1985-war"), 1);
        var before = sim.World.Countries.Select(c => c.Supplies.ToArray()).ToList();
        sim.Run(30 * 24);
        Assert.Contains(sim.World.Countries, c => c.Supplies.Zip(before[c.Index]).Any(p => p.Second > 0 && p.First < p.Second * 9 / 10));
    }

    /// <summary>Hungry divisions may march to better supply, never into worse, and guards do not trade places forever.</summary>
    [Fact]
    public void NobodyStarvingIsSentWhereSupplyIsWorse()
    {
        var sim = new Simulator(Load("1985-war"), 3);
        var guards = new Dictionary<(int, int), int>();
        while (sim.World.Tick < 40 * 24)
        {
            var w = sim.World;
            var starving = w.Formations.Where(f => !f.Destroyed && f.Supply >= SupplyStatus.Critical).Select(f => f.Index).ToHashSet();
            sim.Step();
            foreach (var f in w.Formations.Where(f => !f.Destroyed && f.Order.Kind == OrderKind.Move && f.Order.IssuedTick == w.Tick))
            {
                if (starving.Contains(f.Index) && f.Supply >= SupplyStatus.Critical)
                {
                    int[] reach = [.. w.Countries[f.Country].SupplyReach];
                    Assert.True(reach[f.Order.Target] >= reach[f.Location], $"{f.Def.Id} hour {w.Tick}: {f.Order.Reason}");
                }
                if (f.Order.Reason.StartsWith("Taking over the guard", StringComparison.Ordinal)) guards[(f.Index, f.Order.Target)] = guards.GetValueOrDefault((f.Index, f.Order.Target)) + 1;
            }
        }
        Assert.All(guards, g => Assert.InRange(g.Value, 1, 3));
    }

    /// <summary>Nothing named in these files may be known to the program.</summary>
    [Theory]
    [InlineData("GeoLab.Simulation")]
    [InlineData("GeoLab.Engine")]
    [InlineData("GeoLab.Game")]
    public void TheProgramKnowsNoNameFromThisScenario(string project)
    {
        var s = Load("1985-war");
        var names = s.Countries.SelectMany(c => new[] { c.Name, c.Code }).Concat(s.Alliances.Select(a => a.Name)).Concat(s.Regions.Select(r => r.Name))
            .Concat(s.Headquarters.SelectMany(h => new[] { h.Name, h.ShortName })).Concat(s.Formations.Select(f => f.Name)).Where(n => n.Length > 2).Distinct();
        var known = new Regex(@"\b(" + string.Join('|', names.Select(Regex.Escape)) + @")\b");
        string source = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", project), hidden = Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar;
        var files = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(hidden)).ToList();
        Assert.NotEmpty(files);
        Assert.Empty(files.SelectMany(f => File.ReadLines(f).Where(line => known.IsMatch(line)).Select(line => $"{Path.GetFileName(f)}: {line.Trim()}")));
    }

    private static string Here([CallerFilePath] string path = "") => path;

    private static bool Inside(int x, int y, int[] ring)
    {
        bool odd = false;
        for (int i = 0, j = ring.Length - 2; i < ring.Length; j = i, i += 2)
            if (ring[i + 1] > y != ring[j + 1] > y && x < ring[j] + (double)(y - ring[j + 1]) * (ring[i] - ring[j]) / (ring[i + 1] - ring[j + 1])) odd = !odd;
        return odd;
    }
}
