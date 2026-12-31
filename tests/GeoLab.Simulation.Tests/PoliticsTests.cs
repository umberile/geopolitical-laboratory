using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Simulation.Tests;

public class PoliticsTests
{
    private const int Red = 0, Blue = 1, Green = 2, Grey = 3;

    private static Func<CountryDef, CountryDef> With(string id, Func<CountryDef, CountryDef> change) => c => c.Id == id ? change(c) : c;

    private static Simulator Run(ScenarioFile s, int days, ulong seed = 1)
    {
        var sim = new Simulator(s, seed);
        sim.Run(days * 24);
        return sim;
    }

    private static IEnumerable<SimEvent> Events(Simulator sim, EventKind kind) => sim.World.Events.All.Where(e => e.Kind == kind);

    private static void Set(Simulator sim, string kind, string target, string field, long value) => sim.Intervene(new Intervention(sim.World.Tick, kind, target, field, value));

    /// <summary>Hands a region over and moves whoever stood there out of the way.</summary>
    private static void Take(Simulator sim, int region, int by, int refuge)
    {
        sim.World.Regions[region].Controller = by;
        foreach (var f in sim.World.Formations) if (f.Location == region) f.Location = refuge;
    }

    private static WarAssessment Assess(World w, int a, int b) => Diplomacy.Assess(w, new BalanceOfPower(w), a, b);

    // ---- Peace and war ----------------------------------------------------------------------

    [Fact]
    public void ContentNeighboursStayAtPeace()
    {
        var s = TestWorlds.Rivals(c => c with { Objectives = [], Aggression = 3000 }, tension: 500, opinion: 6000);
        for (ulong seed = 1; seed <= 5; seed++) Assert.Empty(Events(Run(s, 365, seed), EventKind.WarBegan));
    }

    [Fact]
    public void ALeadershipThatSeesMoreToGainThanToLoseGoesToWar()
    {
        var s = TestWorlds.Rivals(With("red", c => c with { Aggression = 9500, Objectives = [new() { Region = "blue-front", Claim = 9500 }] }));
        var sim = Run(s, 3);
        var war = Assert.Single(Events(sim, EventKind.WarBegan));
        Assert.Contains(war.Causes, c => c.Factor == "Claim");
        Assert.Contains(war.Causes, c => c.Factor == "Weighed against it");
        Assert.True(sim.World.Hostile(Red, Blue));
        Assert.Equal((Red, Blue), (sim.World.Wars[0].Attacker, sim.World.Wars[0].Defender));
    }

    [Fact]
    public void NuclearWeaponsOfTheRivalOrItsAllyKeepThePeace()
    {
        foreach (string armed in new[] { "blue", "green" })
        {
            var s = TestWorlds.Rivals(c => c.Id == "red" ? c with { Aggression = 8000, Objectives = [new() { Region = "blue-front", Claim = 6000 }] } : c.Id == armed ? c with { StrategicWeapons = 100 } : c);
            var sim = Run(s, 60);
            Assert.Empty(Events(sim, EventKind.WarBegan));
            Assert.Equal("Nuclear retaliation", Assess(sim.World, Red, Blue).Against[0].Factor);
        }
    }

    [Fact]
    public void EveryConsiderationPointsTheRightWay()
    {
        int Balance(Action<World> change)
        {
            var w = new Simulator(TestWorlds.Rivals(), 1).World;
            change(w);
            return Assess(w, Red, Blue).Balance;
        }
        int usual = Balance(_ => { });
        Assert.True(Balance(w => w.Opinions[Red, Blue] = 0) > usual);
        Assert.True(Balance(w => w.Tensions[Red, Blue] = 9000) > usual);
        Assert.True(Balance(w => w.Formations[4].Personnel = 100) > usual);
        Assert.True(Balance(w => w.Countries[Red].Stability = 1000) < usual);
        Assert.True(Balance(w => w.Countries[Red].WarSupport = 1000) < usual);
        Assert.True(Balance(w => w.Countries[Red].Partners = [(Blue, 1500)]) < usual);
        Assert.True(Balance(w => w.Formations[0].Personnel = 100) < usual);
        Assert.True(Balance(w => w.TruceUntil[Red, Blue] = 1000) < usual);
    }

    [Fact]
    public void AnAssessmentAddsUpToItsReasons()
    {
        var w = new Simulator(TestWorlds.Rivals(With("green", c => c with { BattlefieldWeapons = 10 })), 1).World;
        var a = Assess(w, Red, Blue);
        Assert.Equal(a.Balance, a.For.Sum(x => x.Weight) - a.Against.Sum(x => x.Weight));
        Assert.Equal(a.Balance, Diplomacy.Closest(w, new BalanceOfPower(w), Red)!.Balance);
    }

    [Fact]
    public void ACrisisBeginsWhenTensionIsHighAndCanPass()
    {
        // Two cautious leaderships who fear each other's weapons.
        var s = TestWorlds.Rivals(c => c with { Aggression = 1000, StrategicWeapons = 100, Objectives = [] });
        var sim = new Simulator(s, 3);
        Set(sim, "relation", "red/blue", "tension", 7000);
        sim.Run(25);
        Assert.Single(sim.World.Crises);
        sim.Run(60 * 24);
        Assert.Empty(sim.World.Crises);
        Assert.Empty(sim.World.Wars);
        var eased = Assert.Single(Events(sim, EventKind.CrisisEased));
        Assert.Contains(Events(sim, EventKind.CrisisBegan).Single().Id, eased.CausedBy);
    }

    [Fact]
    public void IncidentsRaiseTensionAndNameTheirCountries()
    {
        var s = TestWorlds.Rivals(c => c with { StrategicWeapons = 100 });
        s = s with { Politics = s.Politics! with { Relations = [s.Politics.Relations[0] with { IncidentsPerDecade = 1000 }], Incidents = [new() { Text = "{a} insults {b}", Severity = 1000, OnlyA = ["blue"] }] } };
        var sim = new Simulator(s, 1);
        while (!Events(sim, EventKind.Incident).Any()) sim.Step();
        Assert.Equal("blue insults red", Events(sim, EventKind.Incident).First().Headline);
        Assert.True(sim.World.Tension(Red, Blue) > 3000);
        Assert.True(sim.World.Tension(Red, Green) > 300, "Allies of a country take part of the strain.");
    }

    // ---- Alliances --------------------------------------------------------------------------

    [Theory]
    [InlineData(10_000, true)]
    [InlineData(500, false)]
    public void AlliesDecideForThemselves(int commitment, bool joins)
    {
        var sim = new Simulator(TestWorlds.Rivals(With("green", c => c with { AllianceCommitment = commitment })), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        Assert.Equal(joins, sim.World.Hostile(Red, Green));
        Assert.True(sim.World.Friendly(Blue, Green));
        var decision = Assert.Single(Events(sim, EventKind.AllianceDecision), e => e.Countries.Contains(Green));
        Assert.Contains(joins ? "joins" : "stays out", decision.Headline, StringComparison.Ordinal);
        Assert.Equal([Events(sim, EventKind.WarBegan).Single().Id], decision.CausedBy);
        // An ally that stays out is not attacked, and does not drift into the war later.
        sim.Run(10 * 24);
        Assert.Equal(joins, sim.World.Hostile(Red, Green));
    }

    [Fact]
    public void AnAllianceCanBreakAndItsGuestsMayStay()
    {
        var s = TestWorlds.Rivals(c => c with { StrategicWeapons = 100 });
        s.Formations[^1] = s.Formations[^1] with { Region = "blue-home" };
        var sim = new Simulator(s, 1);
        Set(sim, "membership", "green/West", "member", 0);
        Assert.False(sim.World.Friendly(Blue, Green));
        Assert.False(sim.World.Sworn(Blue, Green));
        Assert.True(sim.World.Welcome(Green, Blue));
        sim.Run(5 * 24);
        Assert.False(sim.World.Formations[^1].Destroyed);
        Assert.Equal("green leaves West", string.Join("; ", Events(sim, EventKind.AllianceDecision).Select(e => e.Headline)));
        Set(sim, "membership", "green/West", "member", 1);
        Assert.True(sim.World.Sworn(Blue, Green));
    }

    [Fact]
    public void AnAllyWithoutCommitmentLeaves()
    {
        var s = TestWorlds.Rivals(With("grey", c => c with { AllianceCommitment = 1000 }));
        s.Politics!.Relations.Add(new() { A = "red", B = "grey", Opinion = 2000 });
        var sim = Run(s, 45);
        Assert.False(sim.World.IsMember(0, Grey));
        Assert.True(sim.World.IsMember(1, Green));
    }

    [Fact]
    public void AMemberCannotJoinAnEnemysAlliance()
    {
        var sim = new Simulator(TestWorlds.Rivals(), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        Assert.ThrowsAny<ArgumentException>(() => Set(sim, "membership", "red/West", "member", 1));
    }

    // ---- The home front ---------------------------------------------------------------------

    private static ScenarioFile Trading()
    {
        var s = TestWorlds.Rivals(c => c with { StrategicWeapons = 100, Aggression = 1000 });
        return s with { Politics = s.Politics! with { Trade = [new() { From = "red", To = "blue", Value = 20_000 }, new() { From = "blue", To = "red", Value = 20_000 }] } };
    }

    [Fact]
    public void SanctionsHurtBothSidesAndTheirEndHeals()
    {
        var sim = new Simulator(Trading(), 1);
        Assert.Equal([(Blue, 2000)], sim.World.Countries[Red].Partners);
        sim.Run(10 * 24);
        Assert.Equal(Fx.One, sim.World.Countries[Red].Economy);
        Set(sim, "relation", "blue/red", "sanctions", 1);
        Set(sim, "relation", "red/blue", "tension", 5500);
        sim.Run(6 * 24);
        Assert.True(sim.World.Sanctions(Blue, Red));
        Assert.True(sim.World.Countries[Red].Economy < 9900);
        Assert.True(sim.World.Countries[Blue].Economy < 9900);
        Assert.Equal(Fx.One, sim.World.Countries[Green].Economy);
        int stability = sim.World.Countries[Red].Stability;
        Assert.True(stability < 7000);
        Set(sim, "relation", "blue/red", "sanctions", 0);
        Set(sim, "relation", "red/blue", "tension", 0);
        sim.Run(200 * 24);
        Assert.InRange(sim.World.Countries[Red].Economy, 9900, Fx.One);
    }

    [Fact]
    public void WarCutsTradeAndProduction()
    {
        var sim = new Simulator(Trading(), 1);
        sim.Run(24);
        Set(sim, "relation", "red/blue", "war", 1);
        sim.Run(20 * 24);
        Assert.Equal(2000, PoliticsSystem.TradeLost(sim.World, sim.World.Countries[Red]));
        Assert.True(sim.World.Countries[Red].Economy < 9200);
    }

    [Fact]
    public void AGovernmentThatLosesControlFalls()
    {
        var sim = new Simulator(TestWorlds.Rivals(With("blue", c => c with { Stability = 1500 })), 1);
        sim.Run(48);
        var fall = Assert.Single(Events(sim, EventKind.GovernmentFell));
        Assert.Equal([Blue], fall.Countries);
        Assert.NotEmpty(fall.Causes);
        Assert.Contains(Events(sim, EventKind.Unrest), e => e.Countries.Contains(Blue));
        sim.Run(80 * 24);
        Assert.Single(Events(sim, EventKind.GovernmentFell)); // A new government gets time to prove itself.
    }

    [Fact]
    public void ReservistsComeAndGo()
    {
        var s = TestWorlds.Rivals(c => c with { StrategicWeapons = 100, Aggression = 1000, MobilizationDays = 10 });
        for (int i = 0; i < s.Formations.Count; i++) s.Formations[i] = s.Formations[i] with { PeacetimeManning = 5000 };
        var sim = new Simulator(s, 1);
        var f = sim.World.Formations[0];
        Assert.Equal(5000, f.Manning);
        sim.Run(5 * 24);
        Assert.Equal(5000, f.Manning);
        Set(sim, "relation", "red/blue", "tension", 9500);
        sim.Run(8 * 24);
        Assert.Equal(MobilizationGoal.Full, sim.World.Countries[Red].MobilizationGoal);
        Assert.InRange(f.Manning, 8000, Fx.One);
        Set(sim, "relation", "red/blue", "tension", 0);
        sim.Run(40 * 24);
        Assert.Equal(0, sim.World.Countries[Red].Mobilization);
        Assert.InRange(f.Manning, 4900, 5100);
    }

    // ---- Ending a war -----------------------------------------------------------------------

    [Fact]
    public void ExhaustedEnemiesAgreeOnAnArmistice()
    {
        var sim = new Simulator(TestWorlds.Rivals(c => c with { WarSupport = 500, Stability = 5000 }), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        sim.Run(60 * 24);
        Assert.NotEmpty(Events(sim, EventKind.PeaceMade));
        Assert.False(sim.World.Hostile(Red, Blue));
        Assert.Empty(sim.World.Wars);
        Assert.True(sim.World.InTruce(Red, Blue));
        long end = Events(sim, EventKind.PeaceMade).First().Tick;
        Assert.DoesNotContain(sim.World.Events.All, e => e.Kind == EventKind.BattleBegan && e.Tick > end + 1);
    }

    /// <summary>On a map of small regions something changes hands every few days. That alone is no movement.</summary>
    [Theory]
    [InlineData(10_000, true)]
    [InlineData(1_000_000, false)]
    public void OnlyLandThatMattersEndsAStalemate(int population, bool stillStuck)
    {
        var s = TestWorlds.Rivals();
        s = s with { Regions = [.. s.Regions.Select(r => r with { Population = r.Id == "blue-front" ? population : 2_000_000 })] };
        var sim = new Simulator(s, 1);
        Set(sim, "relation", "red/blue", "war", 1);
        var w = sim.World;
        w.Tick += 60 * 24;
        w.Regions[3].Controller = Red;
        w.LastControlTick[3] = w.Tick - 24;
        Assert.Equal(stillStuck, Diplomacy.PeaceMood(w, w.OpenWars[0], Red).Reasons.Any(r => r.Factor == "Stalemate"));
    }

    // ---- Nuclear weapons --------------------------------------------------------------------

    private static Simulator Overrun(int restraint, int redWeapons = 0)
    {
        var s = TestWorlds.Rivals(c => c.Id switch
        {
            "blue" => c with { BattlefieldWeapons = 200, StrategicWeapons = 200, NuclearRestraint = restraint, Population = 0 },
            "red" => c with { StrategicWeapons = redWeapons, BattlefieldWeapons = redWeapons },
            _ => c,
        });
        s = s with { Regions = [.. s.Regions.Select(r => r with { Population = 2_000_000, Industry = 1000 })] };
        var sim = new Simulator(s, 1);
        Set(sim, "relation", "red/blue", "war", 1);
        Take(sim, 3, Red, 4);
        return sim;
    }

    [Fact]
    public void ADesperateLeadershipClimbsStepByStep()
    {
        var sim = Overrun(4000);
        sim.Run(10 * 24);
        Assert.NotEmpty(Events(sim, EventKind.NuclearThreat));
        var strikes = Events(sim, EventKind.NuclearStrike).ToList();
        Assert.NotEmpty(strikes);
        Assert.True(Events(sim, EventKind.NuclearThreat).First().Tick < strikes[0].Tick);
        Assert.All(strikes, e => Assert.NotEmpty(e.Causes));
        Assert.Contains(sim.World.Regions, r => r.Devastation > 0);
        Assert.True(sim.World.Countries.Sum(c => c.CivilianDeaths) > 0);
        Assert.True(sim.World.Countries[Blue].BattlefieldWeapons < 200);
    }

    [Fact]
    public void RestraintHoldsWhenTheDangerIsSmaller()
    {
        var sim = Overrun(10_000);
        Take(sim, 3, Blue, 4);
        sim.Run(3 * 24);
        Assert.Empty(Events(sim, EventKind.NuclearStrike));
    }

    [Fact]
    public void AnAllOutAttackIsAnsweredInTheSameHourAndTheWorldGoesOn()
    {
        var sim = Overrun(4000, redWeapons: 200);
        sim.Run(24);
        NuclearSystem.LaunchEverything(sim.World, sim.World.Countries[Blue], [new("Test", "Test.", 1)], []);
        Assert.Equal(NuclearStep.AllOut, sim.World.Countries[Blue].NuclearStep);
        Assert.Equal(NuclearStep.AllOut, sim.World.Countries[Red].NuclearStep);
        Assert.Equal(0, sim.World.Countries[Red].StrategicWeapons);
        Assert.True(sim.World.Countries[Red].HomelandDevastation > 0, "Most of red's people live beyond the map.");
        Assert.True(sim.World.Countries[Red].CivilianDeaths < 20_000_000);
        sim.Run(100 * 24);
        Assert.True(sim.World.Countries[Red].Economy < 7000);
    }

    // ---- Air power --------------------------------------------------------------------------

    private static ScenarioFile Winged(int red, int blue)
    {
        var s = TestWorlds.Rivals();
        AirWingDef Wing(string id, string country, string region, string type, int count) => new() { Id = id, Name = id, ShortName = id, Country = country, Region = region, Aircraft = type, Count = count, Readiness = 8000 };
        return s with
        {
            Aircraft = [new() { Id = "fighter", Name = "Fighter", AirCombat = 100, RangeKm = 400 }, new() { Id = "striker", Name = "Striker", AirCombat = 10, GroundAttack = 100, RangeKm = 400 }],
            AirWings = [Wing("rf", "red", "red-home", "fighter", red), Wing("rs", "red", "red-home", "striker", red), Wing("bf", "blue", "blue-home", "fighter", blue), Wing("bs", "blue", "blue-home", "striker", blue)],
        };
    }

    [Fact]
    public void TheStrongerAirForceWinsControlAndHelpsItsArmy()
    {
        var sim = new Simulator(Winged(200, 40), 1);
        sim.Run(5 * 24);
        Assert.All(sim.World.Wings, a => Assert.Equal(AirMission.None, a.Mission)); // At peace.
        Set(sim, "relation", "red/blue", "war", 1);
        sim.Run(8 * 24);
        Assert.Equal(AirState.Superior, sim.World.Countries[Red].AirState);
        Assert.Equal(AirState.Inferior, sim.World.Countries[Blue].AirState);
        Assert.Contains(sim.World.Wings, a => a.Country == Red && a.Mission != AirMission.Patrol && a.Target >= 0);
        Assert.InRange(sim.World.Countries[Blue].AircraftLost, 1, 80);
        Assert.InRange(sim.World.Countries[Red].AircraftLost, 1, 200);
        Assert.True(sim.World.Regions[3].Infrastructure < 10_000 || sim.World.Regions[4].Infrastructure < 10_000);
    }

    [Fact]
    public void AWingEscapesWhenItsBaseFalls()
    {
        var sim = new Simulator(Winged(50, 50), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        Take(sim, 3, Red, 5);
        Take(sim, 4, Red, 5);
        sim.Run(12);
        var wing = sim.World.Wings[2];
        Assert.False(wing.Destroyed);
        Assert.Equal("green-home", sim.World.Regions[wing.Base].Def.Id);
        Assert.InRange(wing.Aircraft, 40, 43);
        Assert.NotEmpty(Events(sim, EventKind.WingMoved));
    }

    // ---- The whole --------------------------------------------------------------------------

    [Fact]
    public void AWarWithEverythingInItReplaysAndReloadsExactly()
    {
        var s = Winged(80, 80);
        s = s with
        {
            Countries = [.. s.Countries.Select(c => c with { BattlefieldWeapons = 60, StrategicWeapons = 50, NuclearRestraint = 1500, Population = 0, AircraftPer100Days = 100, MobilizationDays = 5 })],
            Regions = [.. s.Regions.Select(r => r with { Population = 2_000_000, Industry = 500 })],
            Formations = [.. s.Formations.Where(f => f.Id is not ("b2" or "b3")).Select(f => f with { PeacetimeManning = 7000 })],
        };
        var plain = new Simulator(s, 7);
        var saved = new Experiment(s, 7);
        Intervention[] changes = [new(100, "relation", "red/blue", "war", 1), new(300, "country", "blue", "stability", 1000), new(150, "wing", "bf", "aircraft", 5)];
        for (int hour = 0; hour < 60 * 24; hour++)
        {
            foreach (var i in changes.Where(i => i.Tick == hour))
            {
                plain.Intervene(i);
                saved.Intervene(i.Kind, i.Target, i.Field, i.Value);
            }
            if (hour % 97 == 0) saved = SaveFile.Decode(SaveFile.Encode(saved));
            plain.Step();
            saved.Step();
            Assert.Equal(plain.StateHash(), saved.Simulator.StateHash());
        }
        Assert.All(plain.World.Events.All, e => Assert.NotEmpty(e.Causes));
        Assert.All(plain.World.Events.All, e => Assert.All(e.CausedBy, id => Assert.InRange(id, 0, e.Id - 1)));
        Assert.True(Events(plain, EventKind.NuclearStrike).Any(), string.Join("\n", plain.World.Events.All.Where(e => e.Importance > 1).Select(e => $"{e.Tick / 24} {e.Headline}")));
    }

    [Fact]
    public void MistakesInPoliticalDataAreAllReported()
    {
        var s = Winged(10, 10);
        var problems = ScenarioLoader.Validate(s with
        {
            AirWings = [.. s.AirWings, s.AirWings[0] with { Id = "x", Region = "blue-home" }, s.AirWings[0] with { Id = "y", Aircraft = "kite" }],
            Politics = new()
            {
                Relations = [new() { A = "red", B = "blue", Tension = 20_000 }, new() { A = "blue", B = "red" }, new() { A = "red", B = "red" }],
                Trade = [new() { From = "red", To = "nowhere", Value = 1 }], Sanctions = [new() { By = "x", Against = "red" }],
                Treaties = [new() { Name = "T", Members = ["red", "mars"] }], Incidents = [new() { Text = "Nothing" }],
            },
        });
        Assert.Equal(9, problems.Count);
    }

    // ---- Faults found in review -------------------------------------------------------------

    [Fact]
    public void APeaceMadeByThePlayerHolds()
    {
        for (ulong seed = 1; seed <= 4; seed++)
        {
            var sim = new Simulator(TestWorlds.Rivals(), seed);
            Set(sim, "relation", "red/blue", "war", 1);
            sim.Run(20 * 24);
            Set(sim, "relation", "red/blue", "war", 0);
            long peace = sim.World.Tick;
            Assert.True(sim.World.InTruce(Red, Blue));
            sim.Run(60 * 24);
            Assert.DoesNotContain(Events(sim, EventKind.WarBegan), e => e.Tick >= peace);
        }
    }

    [Fact]
    public void ArmiesStandDownAfterAnArmistice()
    {
        var sim = new Simulator(TestWorlds.Rivals(c => c with { MobilizationDays = 5 }, tension: 1500), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        sim.Run(30 * 24);
        Assert.True(sim.World.Countries[Red].Mobilization > 5000);
        Set(sim, "relation", "red/blue", "war", 0);
        sim.Run(300 * 24);
        Assert.All(sim.World.Countries, c => Assert.Equal(0, c.Mobilization));
    }

    [Fact]
    public void AlliesWhoJoinBreakTheirOwnTreaties()
    {
        var s = TestWorlds.Rivals();
        s = s with { Politics = s.Politics! with { Treaties = [new() { Name = "Pact of grey and blue", Members = ["grey", "blue"], NonAggression = true }] } };
        var sim = new Simulator(s, 1);
        Set(sim, "relation", "red/blue", "war", 1);
        Assert.True(sim.World.Hostile(Grey, Blue));
        Assert.Empty(sim.World.Promises(Grey, Blue));
        Assert.Contains(sim.World.Events.All, e => e.Changes.Any(c => c.Entity == "Pact of grey and blue" && c.To == "Broken"));
    }

    [Fact]
    public void ANewWarDoesNotCountTheLossesOfTheLast()
    {
        var sim = new Simulator(TestWorlds.Rivals(), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        sim.Run(20 * 24);
        var red = sim.World.Countries[Red];
        Assert.True(red.CasualtiesInWar > 0);
        Set(sim, "relation", "red/blue", "war", 0);
        Set(sim, "relation", "red/blue", "war", 1);
        Assert.Equal(0, red.CasualtiesInWar);
        Assert.True(red.Casualties > 0);
    }

    [Fact]
    public void FormationsCutOffByAnArmisticeAreLetThrough()
    {
        var sim = new Simulator(TestWorlds.Rivals(), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        sim.Run(24);
        foreach (var f in sim.World.Formations) f.Location = f.Country switch { Red => 1, Grey => 0, Blue => 3, _ => 5 };
        sim.World.Formations[0].Location = 4; // Behind blue's lines, with no way back.
        Set(sim, "relation", "red/blue", "war", 0);
        sim.Run(48);
        Assert.False(sim.World.Formations[0].Destroyed);
        Assert.Equal(Red, sim.World.Regions[sim.World.Formations[0].Location].Controller);
        Assert.Contains(sim.World.Events.All, e => e.Headline.Contains("is let through", StringComparison.Ordinal));
    }

    [Fact]
    public void DeclaringAWarTwiceDragsNobodyIn()
    {
        var sim = new Simulator(TestWorlds.Rivals(With("green", c => c with { AllianceCommitment = 500 })), 1);
        Set(sim, "relation", "red/blue", "war", 1);
        Assert.False(sim.World.Hostile(Red, Green));
        int events = sim.World.Events.All.Count;
        Set(sim, "relation", "red/blue", "war", 1);
        Assert.False(sim.World.Hostile(Red, Green));
        Assert.Equal(events, sim.World.Events.All.Count);
        Set(sim, "relation", "red/blue", "war", 0);
        Assert.DoesNotContain(Green, Events(sim, EventKind.Intervention).Last().Countries);
    }

    [Fact]
    public void TheOrderOfCountriesDoesNotChooseTheAggressor()
    {
        var s = TestWorlds.Rivals(tension: 9500);
        var flipped = s with { Countries = [.. s.Countries.Reverse<CountryDef>()] };
        foreach (var world in new[] { s, flipped })
        {
            var sim = Run(world, 3);
            Assert.NotEmpty(Events(sim, EventKind.WarBegan));
            Assert.Equal("red", sim.World.Countries[sim.World.Wars[0].Attacker].Def.Id);
        }
    }

    [Fact]
    public void NewAlliesLiftTheirSanctions()
    {
        var sim = new Simulator(TestWorlds.Rivals(), 1);
        Set(sim, "relation", "green/grey", "sanctions", 1);
        Set(sim, "membership", "grey/East", "member", 0);
        Set(sim, "membership", "grey/West", "member", 1);
        Assert.False(sim.World.Sanctions(Green, Grey));
    }

    [Fact]
    public void AnArsenalIsNeverLargerThanItIs()
    {
        var sim = Overrun(10_000, redWeapons: 1);
        NuclearSystem.LaunchEverything(sim.World, sim.World.Countries[Blue], [new("Test", "Test.", 1)], []);
        Assert.NotEqual(NuclearStep.AllOut, sim.World.Countries[Red].NuclearStep); // Its only weapon was destroyed.
        Assert.Equal(0, sim.World.Countries[Blue].CivilianDeaths);
    }

    [Fact]
    public void FearOfTheAnswerHoldsBackAnAllOutAttack()
    {
        var sim = Overrun(4000, redWeapons: 200);
        var (red, blue) = (sim.World.Countries[Red], sim.World.Countries[Blue]);
        int feared = NuclearSystem.AllOutRestraint(sim.World, blue);
        red.StrategicWeapons = 0;
        Assert.Equal(sim.World.Rules.AssuredDestruction, feared - NuclearSystem.AllOutRestraint(sim.World, blue));
    }

    [Fact]
    public void AnAllOutAttackSparesTheAttackersOwnArmies()
    {
        var sim = Overrun(10_000, redWeapons: 200);
        var own = sim.World.Formations.Where(f => f.Country == Red).ToList();
        own[0].Location = 3; // On blue's land, which red holds.
        int before = own[0].Personnel;
        sim.World.Countries[Blue].StrategicWeapons = 0;
        NuclearSystem.LaunchEverything(sim.World, sim.World.Countries[Red], [new("Test", "Test.", 1)], []);
        Assert.Equal(before, own[0].Personnel);
        Assert.Equal(0, sim.World.Regions[3].Devastation);
        Assert.True(sim.World.Regions[4].Devastation > 0);
        Assert.Contains(4, Events(sim, EventKind.NuclearStrike).Last().Regions);
    }

    [Fact]
    public void AnEmptySkyCostsAlmostNothing()
    {
        var s = Winged(100, 100);
        s = s with { AirWings = [.. s.AirWings.Where(a => a.Id is "rf" or "rs")] };
        var sim = new Simulator(s, 1);
        Set(sim, "relation", "red/blue", "war", 1);
        sim.World.Regions[3].Controller = Blue;
        sim.Run(40 * 24);
        Assert.True(sim.World.Wings[0].Aircraft >= 95, $"{sim.World.Wings[0].Aircraft} fighters were left, though the enemy has none.");
    }

    [Fact]
    public void WingsAreMadeUpInPeacetime()
    {
        var s = Winged(100, 100);
        var sim = new Simulator(s with { Countries = [.. s.Countries.Select(c => c with { AircraftPer100Days = 100 })] }, 1);
        Set(sim, "wing", "rf", "aircraft", 60);
        sim.World.Wings[0].Readiness = 3000;
        sim.Run(100 * 24);
        Assert.Equal(100, sim.World.Wings[0].Aircraft);
        Assert.True(sim.World.Wings[0].Readiness > 7000);
    }

    [Fact]
    public void WorldsWithoutPoliticsKeepTheirOldCombatRule()
    {
        var plain = new Simulator(TestWorlds.Duel(), 1).World;
        var political = new Simulator(TestWorlds.Rivals(), 1).World;
        plain.Formations[0].Personnel = political.Formations[0].Personnel = 3900; // 30%
        Assert.True(CombatModel.BasePower(plain, plain.Formations[0], attacking: true) > CombatModel.BasePower(political, political.Formations[0], attacking: true));
    }

    [Fact]
    public void ImpossibleNumbersAreRefused()
    {
        var s = TestWorlds.Rivals();
        Assert.Single(ScenarioLoader.Validate(s with { Rules = s.Rules with { StrikeDevastation = 0 } }));
        Assert.Single(ScenarioLoader.Validate(s with { Regions = [s.Regions[0] with { Population = -5 }, .. s.Regions.Skip(1)] }));
    }
}
