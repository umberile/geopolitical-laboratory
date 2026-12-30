using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Tests;

/// <summary>What armies carry and consume comes from the scenario, so any age can be described.</summary>
public partial class EraTests
{
    private const int Grain = 0, Javelins = 1;

    /// <summary>The duel fought on foot, with grain and javelins in place of fuel and ammunition.</summary>
    private static ScenarioFile Ancient(int redGrain = 5000)
    {
        var duel = TestWorlds.Duel();
        return duel with
        {
            Id = "ancient", Start = new SimDate(-430, 4, 1),
            Equipment = [new() { Id = "shields", Name = "Shields", Attack = 1, Defense = 2 }, new() { Id = "horses", Name = "Horses", Attack = 4, Defense = 1 }],
            Supplies =
            [
                new() { Id = "grain", Name = "Grain", AttackWithout = 5000, DefenseWithout = 6000, EnoughDays = 20_000, SpeedWithout = 6000, DaysToAttack = 30_000, DaysToAbandon = 5000 },
                new() { Id = "javelins", Name = "Javelins", AttackWithout = 7000, DefenseWithout = 8000 },
            ],
            Countries = [.. duel.Countries.Select(c => c with { SupplyStock = new() { ["grain"] = c.Id == "red" ? redGrain : 5000, ["javelins"] = 500 } })],
            Templates =
            [
                new()
                {
                    Id = "armored", Name = "Horse and foot", Symbol = [SymbolMark.Slash], Personnel = 6000, SpeedKmPerDay = 25, CarriedDays = 8,
                    Equipment = new() { ["shields"] = 5000, ["horses"] = 800 },
                    Supplies = new() { ["grain"] = new() { Idle = 10, Moving = 11, Combat = 12 }, ["javelins"] = new() { Combat = 1 } },
                },
                new()
                {
                    Id = "infantry", Name = "Spearmen", Personnel = 6000, SpeedKmPerDay = 20, CarriedDays = 8,
                    Equipment = new() { ["shields"] = 5500 }, Supplies = new() { ["grain"] = new() { Idle = 6, Moving = 6, Combat = 6 } },
                },
            ],
        };
    }

    [Fact]
    public void AnAncientWarRunsWithoutAnyModernSupply()
    {
        var sim = new Simulator(ScenarioLoader.Parse(ScenarioLoader.Serialize(Ancient())), 1);
        sim.Run(60 * 24);
        Assert.Contains(sim.World.Events.All, e => e.Kind == EventKind.BattleBegan);
        Assert.Contains(sim.World.Events.All, e => e.Kind == EventKind.RegionCaptured);
        Assert.DoesNotContain(sim.World.Events.All.SelectMany(e => e.Causes), c => Modern().IsMatch(c.Factor + c.Detail));
        Assert.Equal(["supply:grain", "supply:javelins"], Interventions.FieldsOf(sim.World, "country").Select(f => f.Name).Where(n => n.StartsWith("supply:")));
    }

    [Fact]
    public void EachSupplyHasTheEffectItsScenarioDescribes()
    {
        World With(int supply)
        {
            var w = new Simulator(Ancient(), 1).World;
            if (supply >= 0) w.Formations[0].Supplies[supply] = 0;
            return w;
        }
        long Attack(World w) => CombatModel.AttackPower(w, w.Formations[0], 2, new int[CombatModel.FactorCount(w)]);
        long fed = Attack(With(-1));
        Assert.InRange(Attack(With(Grain)), fed * 49 / 100, fed * 51 / 100);
        Assert.InRange(Attack(With(Javelins)), fed * 69 / 100, fed * 71 / 100);

        int speed = MovementSystem.Speed(With(-1), With(-1).Formations[0], 0);
        Assert.InRange(MovementSystem.Speed(With(Grain), With(Grain).Formations[0], 0), speed * 59 / 100, speed * 61 / 100);
        Assert.Equal(speed, MovementSystem.Speed(With(Javelins), With(Javelins).Formations[0], 0));
    }

    /// <summary>The spearmen carry no javelins, so having none is not a shortage.</summary>
    [Fact]
    public void ASupplyAFormationDoesNotUseCannotRunOut()
    {
        var w = new Simulator(Ancient(), 1).World;
        var spearmen = w.Formations[3];
        Assert.False(spearmen.Uses(Javelins));
        Assert.Equal(spearmen.SupplyDays(Grain), spearmen.ScarcestDays);
        LogisticsSystem.Deliver(w);
        Assert.Equal(0, spearmen.Supplies[Javelins]);
        Assert.Equal(SupplyStatus.Full, spearmen.Supply);
    }

    [Fact]
    public void HungerEndsAnOffensive()
    {
        var sim = new Simulator(Ancient(redGrain: 0), 1);
        sim.Run(60 * 24);
        Assert.DoesNotContain(sim.World.Events.All, e => e.Kind == EventKind.RegionCaptured && e.Countries[0] == 0);
        Assert.Contains(sim.World.Events.All.SelectMany(e => e.Causes), c => c.Detail.Contains("grain"));
    }

    [Fact]
    public void AWorldWithoutEquipmentOrSuppliesStillRuns()
    {
        var bare = TestWorlds.Duel();
        bare = bare with
        {
            Equipment = [], Supplies = [], Rules = new RulesDef { PersonnelAttack = 40 },
            Countries = [.. bare.Countries.Select(c => c with { SupplyStock = [] })],
            Templates = [.. bare.Templates.Select(t => t with { Equipment = [], Supplies = [] })],
        };
        var sim = new Simulator(bare, 1);
        sim.Run(30 * 24);
        Assert.Contains(sim.World.Events.All, e => e.Kind == EventKind.BattleBegan);
        Assert.All(sim.World.Formations.Where(f => !f.Destroyed), f => Assert.True(f.Supply is SupplyStatus.Full or SupplyStatus.CutOff));
    }

    [Fact]
    public void UnknownEquipmentAndSuppliesAreReported()
    {
        var duel = TestWorlds.Duel();
        var problems = ScenarioLoader.Validate(duel with
        {
            Countries = [duel.Countries[0] with { SupplyStock = new() { ["hay"] = 1 } }, duel.Countries[1] with { EquipmentStock = new() { ["tanks"] = -1 } }],
            Templates = [duel.Templates[0] with { Equipment = new() { ["zeppelins"] = 1 }, Supplies = new() { ["ammo"] = new() { Idle = 5 } } }, duel.Templates[1]],
        });
        Assert.Contains(problems, p => p.Contains("'hay'"));
        Assert.Contains(problems, p => p.Contains("'tanks' is -1"));
        Assert.Contains(problems, p => p.Contains("'zeppelins'"));
        Assert.Contains(problems, p => p.Contains("supply 'ammo' combat is 0"));
    }

    /// <summary>Names from a particular age or war belong in scenario files only.</summary>
    [Theory]
    [InlineData("GeoLab.Simulation")]
    [InlineData("GeoLab.Engine")]
    [InlineData("GeoLab.Game")]
    public void TheProgramNamesNoEra(string project)
    {
        string source = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", project);
        var files = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)).ToList();
        Assert.NotEmpty(files);
        // Comments may give examples. Code may not.
        var named = files.SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetFileName(f), Line: i + 1, Code: Comment().Replace(line, ""))))
            .Where(x => Modern().IsMatch(x.Code)).Select(x => $"{x.File}:{x.Line} {x.Code.Trim()}");
        Assert.Empty(named);
    }

    private static string Here([CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"//.*$")]
    private static partial Regex Comment();

    [GeneratedRegex(@"\b(1985|tanks?|fuel|ammo|ammunition|artillery|carriers?|armou?red|mechani[sz]ed|german\w*|soviet\w*|nato|warsaw|pact)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Modern();
}
