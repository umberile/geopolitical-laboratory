using GeoLab.Simulation.Ai;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Scenario;
using GeoLab.Simulation.Systems;

namespace GeoLab.Simulation.Tests;

/// <summary>One check per rule, so that breaking a single mechanic names the mechanic.</summary>
public class MechanicsTests
{
    private const int Red = 0, Blue = 1, RedHome = 0, RedFront = 1, BlueFront = 2, BlueHome = 3;

    private static World Duel(Func<ScenarioFile, ScenarioFile>? change = null) =>
        new Simulator((change ?? (s => s))(TestWorlds.Duel()), 1).World;

    private static ScenarioFile WithRegion(ScenarioFile s, string id, Func<RegionDef, RegionDef> change) =>
        s with { Regions = s.Regions.Select(r => r.Id == id ? change(r) : r).ToList() };

    private static ScenarioFile WithRoads(ScenarioFile s, Func<ConnectionDef, ConnectionDef> change) =>
        s with { Connections = s.Connections.Select(change).ToList() };

    private static long Attack(World w) => CombatModel.AttackPower(w, w.Formations[0], BlueFront, new int[CombatModel.FactorCount(w)]);
    private static long Defense(World w) => CombatModel.DefensePower(w, w.Formations[3], new int[CombatModel.FactorCount(w)]);

    // ---- Combat -----------------------------------------------------------------------------

    [Fact]
    public void RiversWeakenAttackers() =>
        Assert.True(Attack(Duel(s => WithRoads(s, c => c with { River = true }))) < Attack(Duel()) * 9 / 10);

    [Fact]
    public void GroundFortsAndDiggingInHelpDefenders()
    {
        long open = Defense(Duel());
        Assert.True(Defense(Duel(s => WithRegion(s, "blue-front", r => r with { Terrain = Terrain.Mountains }))) > open * 12 / 10);
        Assert.True(Defense(Duel(s => WithRegion(s, "blue-front", r => r with { Fortification = 3000 }))) > open * 12 / 10);
        var w = Duel();
        for (int i = 0; i < 200; i++) RecoverySystem.Hourly(w);
        Assert.Equal(w.Rules.MaxEntrenchment, w.Formations[3].Entrenchment);
    }

    [Fact]
    public void TerrainLimitsHowManyCanFight()
    {
        long Power(int width)
        {
            var w = Duel(s => s with { Rules = new RulesDef { TerrainFrontage = [width, width, width, width, width, width] } });
            for (int i = 0; i < 3; i++) Orders.Issue(w, w.Formations[i], OrderKind.Attack, BlueFront, "Test.");
            CombatSystem.Step(w);
            return w.Battles[0].AttackPower;
        }
        Assert.True(Power(3) > Power(1) * 5 / 2);
    }

    [Fact]
    public void AttackingFromSeveralSidesHelps()
    {
        var w = Duel();
        w.Formations[1].Location = BlueHome;
        w.Regions[BlueHome].Controller = Red;
        for (int i = 0; i < 2; i++) Orders.Issue(w, w.Formations[i], OrderKind.Attack, BlueFront, "Test.");
        CombatSystem.Step(w);
        Assert.Equal(Fx.One + w.Rules.FlankBonus, w.Battles[0].AttackFactors[(int)CombatFactor.Flanking]);
    }

    [Fact]
    public void UnrelatedBattlesDoNotChangeLocalLuck()
    {
        (int, int) Fight(int earlierBattles)
        {
            var w = Duel();
            w.NextBattleId = earlierBattles;
            Orders.Issue(w, w.Formations[0], OrderKind.Attack, BlueFront, "Test.");
            CombatSystem.Step(w);
            return (w.Formations[0].Organization, w.Formations[3].Organization);
        }
        Assert.Equal(Fight(0), Fight(7));
    }

    [Fact]
    public void EncircledFormationsFightOnAndThenSurrender()
    {
        var sim = new Simulator(TestWorlds.Duel(), 1);
        var w = sim.World;
        w.Regions[BlueHome].Controller = Red;
        w.Formations[1].Location = BlueHome;
        while (!w.Formations[3].Destroyed && w.Tick < 60 * 24) sim.Step();
        var end = w.Events.All.Single(e => e.Kind == EventKind.FormationDestroyed);
        Assert.Contains(end.Causes, c => c.Factor is "Encircled" or "Losses");
        Assert.DoesNotContain(w.Events.All, e => e.Kind == EventKind.FormationRetreated && e.Formations.Contains(3));
    }

    [Fact]
    public void FormationsWithAlmostNobodyLeftAreRemoved()
    {
        var w = Duel();
        w.Formations[3].Personnel = 100;
        Orders.Issue(w, w.Formations[0], OrderKind.Attack, BlueFront, "Test.");
        CombatSystem.Step(w);
        Assert.True(w.Formations[3].Destroyed);
    }

    // ---- Movement and control ---------------------------------------------------------------

    [Fact]
    public void GroundFuelAndTirednessSlowMovement()
    {
        int open = MovementSystem.Speed(Duel(), Duel().Formations[0], RedHome);
        var marsh = Duel(s => WithRegion(s, "red-home", r => r with { Terrain = Terrain.Marsh }));
        Assert.True(MovementSystem.Speed(marsh, marsh.Formations[0], RedHome) < open * 7 / 10);
        var dry = Duel();
        dry.Formations[0].Supplies[TestWorlds.Fuel] = 0;
        Assert.True(MovementSystem.Speed(dry, dry.Formations[0], RedHome) < open / 3);
        var tired = Duel();
        tired.Formations[0].Fatigue = Fx.One;
        Assert.True(MovementSystem.Speed(tired, tired.Formations[0], RedHome) < open);
    }

    [Fact]
    public void FormationsCaughtWithdrawingAreOverrunAndItIsRecorded()
    {
        var w = Duel();
        var victim = w.Formations[3];
        WithdrawalSystem.Retreat(w, victim, BlueHome, [new EventCause("Test", "Test.", 1)], []);
        int before = victim.Personnel;
        var attacker = w.Formations[0];
        Orders.Issue(w, attacker, OrderKind.Attack, BlueFront, "Test.");
        attacker.NextRegion = BlueFront;
        attacker.ProgressMeters = 59_999;
        MovementSystem.Step(w);

        Assert.Equal(before - before * 15 / 100, victim.Personnel);
        var overrun = w.Events.All.Single(e => e.Kind == EventKind.FormationOverrun);
        Assert.Contains(3, overrun.Formations);
        Assert.Equal(EventKind.RegionCaptured, w.Events.All[overrun.CausedBy[0]].Kind);
        Assert.Contains(overrun.Changes, c => c.Property == "Personnel");
    }

    /// <summary>What a region means to a country depends on who lives there, not on how finely the map is cut.</summary>
    [Fact]
    public void LostLandCountsForItsPeople()
    {
        int Cost(int population, bool capital = false)
        {
            var w = Duel(s => s with
            {
                Regions = [.. s.Regions.Select(r => r.Id switch
                {
                    "blue-front" => r with { Population = population, Capital = capital },
                    "blue-home" => r with { Population = 1_000_000 - population, Capital = !capital },
                    _ => r,
                })],
                Formations = [s.Formations[0]],
            });
            int before = w.Countries[Blue].WarSupport;
            var f = w.Formations[0];
            Orders.Issue(w, f, OrderKind.Attack, BlueFront, "Test.");
            f.NextRegion = BlueFront;
            f.ProgressMeters = 59_999;
            MovementSystem.Step(w);
            Assert.Equal(Red, w.Regions[BlueFront].Controller);
            return before - w.Countries[Blue].WarSupport;
        }
        Assert.Equal(350, Cost(100_000));
        Assert.Equal(2 * Cost(100_000), Cost(200_000));
        Assert.Equal(1200, Cost(100_000, capital: true));
    }

    /// <summary>A retreat whose refuge falls must find another, even from a region already lost.</summary>
    [Fact]
    public void RetreatsKeepMovingWhenTheirRefugeFalls()
    {
        var w = Duel(s => s with
        {
            Regions = [.. s.Regions, s.Regions[3] with { Id = "blue-side", Name = "blue-side", DepotCapacity = 0 }],
            Connections = [.. s.Connections, new() { A = "blue-front", B = "blue-side", LengthKm = 60, Capacity = 5000 }],
        });
        var f = w.Formations[3];
        WithdrawalSystem.Retreat(w, f, BlueHome, [new EventCause("Test", "Test.", 1)], []);
        w.Regions[BlueFront].Controller = Red;
        w.Regions[BlueHome].Controller = Red;
        WithdrawalSystem.Step(w);
        MovementSystem.Step(w);
        Assert.Equal(4, f.NextRegion);
        Assert.True(f.ProgressMeters > 0);
    }

    [Fact]
    public void AlliesReturnLandToItsOwner()
    {
        var w = Duel(s => s with
        {
            Countries = [.. s.Countries, s.Countries[1] with { Id = "green", Name = "green", Code = "green" }],
            Alliances = [new() { Name = "Pact", Members = ["red", "green"] }],
            Regions = s.Regions.Select(r => r.Id == "blue-front" ? r with { Owner = "green", Controller = "blue" } : r).ToList(),
            Formations = s.Formations.Take(1).ToList(),
        });
        var f = w.Formations[0];
        Orders.Issue(w, f, OrderKind.Attack, BlueFront, "Test.");
        f.NextRegion = BlueFront;
        f.ProgressMeters = 59_999;
        MovementSystem.Step(w);
        Assert.Equal(2, w.Regions[BlueFront].Controller);
        Assert.Equal(EventKind.RegionLiberated, w.Events.All[^1].Kind);
    }

    // ---- Supply and recovery ----------------------------------------------------------------

    [Fact]
    public void RoadsAndDepotsLimitDeliveries()
    {
        long Delivered(Func<ScenarioFile, ScenarioFile> change)
        {
            var w = Duel(change);
            w.Formations[0].Supplies.Fill(0);
            LogisticsSystem.Deliver(w);
            return w.Formations[0].Supplies.Sum();
        }
        long normal = Delivered(s => s);
        Assert.True(Delivered(s => WithRoads(s, c => c with { Capacity = 400 })) < normal / 2);
        Assert.True(Delivered(s => WithRegion(s, "red-home", r => r with { DepotCapacity = 400 })) < normal / 2);
        Assert.True(Delivered(s => WithRoads(s, c => c with { LengthKm = 1000 })) < normal / 2);
    }

    [Fact]
    public void LosingTheDepotCutsSupplyAndNamesTheLoss()
    {
        var w = Duel();
        w.LastControlEvent[RedHome] = 0;
        w.Regions[RedHome].Controller = Blue;
        LogisticsSystem.Deliver(w);
        Assert.Equal(SupplyStatus.CutOff, w.Formations[0].Supply);
        var cut = w.Events.All.First(e => e.Kind == EventKind.SupplyWorsened);
        Assert.Equal([0], cut.CausedBy);
        int organization = w.Formations[0].Organization;
        RecoverySystem.Hourly(w);
        Assert.True(w.Formations[0].Organization < organization);
    }

    [Fact]
    public void MarchingAndFightingWearFormationsDownAndRestRestoresThem()
    {
        var w = Duel();
        var f = w.Formations[0];
        f.NextRegion = RedHome;
        int readiness = f.Readiness, maintenance = f.Maintenance;
        RecoverySystem.Hourly(w);
        Assert.True(f.Fatigue > 0 && f.Readiness < readiness && f.Maintenance < maintenance);

        f.NextRegion = -1;
        f.InBattle = true;
        (readiness, maintenance) = (f.Readiness, f.Maintenance);
        RecoverySystem.Hourly(w);
        Assert.True(f.Readiness < readiness && f.Maintenance < maintenance);

        f.InBattle = false;
        f.Organization = 5000;
        Orders.Issue(w, f, OrderKind.Rest, -1, "Test.");
        (readiness, maintenance, int fatigue) = (f.Readiness, f.Maintenance, f.Fatigue);
        RecoverySystem.Hourly(w);
        Assert.True(f.Readiness > readiness && f.Maintenance > maintenance && f.Fatigue < fatigue && f.Organization > 5000);
    }

    [Fact]
    public void ReplacementsComeFromNationalStocks()
    {
        var w = Duel();
        var f = w.Formations[0];
        var red = w.Countries[Red];
        f.Personnel = 6000;
        f.Equipment[0] = 100;
        f.Damaged[0] = 50;
        red.Manpower = 100;
        red.EquipmentStock[0] = 3;
        RecoverySystem.Daily(w);
        Assert.Equal(6100, f.Personnel);
        Assert.Equal(0, red.Manpower);
        Assert.Equal(0, red.EquipmentStock[0]);
        Assert.True(f.Equipment[0] > 103 && f.Damaged[0] < 50);
    }

    [Fact]
    public void LostIndustryStopsProducing()
    {
        var w = Duel(s => WithRegion(WithRegion(s, "red-home", r => r with { Industry = 30 }), "red-front", r => r with { Industry = 10 }));
        Assert.Equal(Fx.One, EconomySystem.IndustryShare(w, w.Countries[Red]));
        w.Regions[RedHome].Controller = Blue;
        Assert.Equal(2500, EconomySystem.IndustryShare(w, w.Countries[Red]));
    }

    [Fact]
    public void ForeignIndustryHeldAtTheStartDoesNotCutProduction()
    {
        var w = Duel(s => WithRegion(WithRegion(s, "red-home", r => r with { Industry = 10 }), "red-front", r => r with { Owner = "blue", Controller = "red", Industry = 30 }));
        Assert.Equal(Fx.One, EconomySystem.IndustryShare(w, w.Countries[Red]));
    }

    [Fact]
    public void HugeProductionCannotOverflow()
    {
        var most = new Dictionary<string, int> { ["tanks"] = 1_000_000_000 };
        var sim = new Simulator(TestWorlds.Duel(war: false) with
        {
            Countries = TestWorlds.Duel().Countries.Select(c => c with { EquipmentStock = most, EquipmentPer100Days = most, ManpowerStock = 1_000_000_000, ManpowerPerDay = 1_000_000_000 }).ToList(),
        }, 1);
        sim.Run(130 * 24);
        Assert.All(sim.World.Countries, c => Assert.True(c.Manpower > 0 && c.EquipmentStock[0] > 0));
    }

    [Fact]
    public void ExtremeRulesCannotOverflowCombatPower()
    {
        var w = Duel(s => WithRegion(s with
        {
            Rules = new RulesDef { PersonnelDefense = 10_000, TerrainDefense = [100_000, 100_000, 100_000, 100_000, 100_000, 100_000], MaxEntrenchment = 100_000 },
            Equipment = Enumerable.Range(0, 32).Select(i => new EquipmentDef { Id = $"e{i}", Name = "Extreme", Attack = 10_000, Defense = 10_000 }).ToList(),
            Countries = s.Countries.Select(c => c with { EquipmentStock = [], EquipmentPer100Days = [] }).ToList(),
            Templates = s.Templates.Select(t => t with { Quality = 100_000, Personnel = 200_000, Equipment = Enumerable.Range(0, 32).ToDictionary(i => $"e{i}", _ => 100_000) }).ToList(),
        }, "blue-front", r => r with { Fortification = 10_000 }));
        w.Formations[3].Entrenchment = 100_000;
        Assert.True(Defense(w) > 0);
    }

    // ---- Decisions --------------------------------------------------------------------------

    [Fact]
    public void WeakPublicSupportRestrainsLeaders()
    {
        Stance With(int support)
        {
            var w = Duel();
            w.Countries[Red].WarSupport = support;
            IntelligenceSystem.Step(w);
            StrategicAi.Review(w, w.Countries[Red]);
            return w.Countries[Red].Stance;
        }
        Assert.Equal(Stance.Offensive, With(8000));
        Assert.Equal(Stance.Limited, With(4000));
        Assert.Equal(Stance.Defensive, With(1000));
    }

    [Fact]
    public void ExhaustedFormationsRestAndAreNotSentToAttack()
    {
        var sim = new Simulator(TestWorlds.Duel(), 1);
        for (int i = 0; i < 3; i++) sim.World.Formations[i].Organization = 3000;
        sim.Step();
        Assert.All(sim.World.Formations.Take(3), f => Assert.NotEqual(OrderKind.Attack, f.Order.Kind));
        Assert.Contains(sim.World.Formations.Take(3), f => f.Order.Reason.Contains("recover", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReservesConcentrateAndEmptySectorsAreCovered()
    {
        var sim = new Simulator(TestWorlds.Duel() with
        {
            Formations = TestWorlds.Duel().Formations.Select(f => f.Country == "red" ? f with { Region = "red-home" } : f).ToList(),
        }, 1);
        sim.Step();
        Assert.Contains(sim.World.Formations.Take(3), f => f.Order is { Kind: OrderKind.Move, Target: RedFront });
    }

    [Fact]
    public void AFailedAttackMakesTheCommandWary()
    {
        int Attacks(long setback)
        {
            var sim = new Simulator(TestWorlds.Duel() with
            {
                Rules = new RulesDef { SetbackCaution = 90_000 },
            }, 1);
            sim.World.Countries[Red].SetbackTick[BlueFront] = setback;
            sim.Run(24);
            return sim.World.Events.All.Count(e => e.Kind == EventKind.AttackOrdered);
        }
        Assert.Equal(1, Attacks(-1));
        Assert.Equal(0, Attacks(0));
    }

    [Fact]
    public void ALaterWarStartsWithAPictureOfTheEnemy()
    {
        var sim = new Simulator(TestWorlds.Duel(war: false), 1);
        sim.Run(48);
        sim.Intervene(new Intervention(48, "relation", "red/blue", "war", 1));
        sim.Step();
        Assert.True(sim.World.Countries[Red].EnemyEstimate[BlueFront] > 0);
        Assert.Equal(48, sim.World.Countries[Red].EstimateTick[BlueHome]);
    }

    // ---- Partial wars -----------------------------------------------------------------------

    /// <summary>A garrison at peace with whoever takes the ground under it must leave, not linger.</summary>
    [Fact]
    public void GarrisonsLeaveLandTheyMayNoLongerStandOn()
    {
        var w = Duel(s => s with { Wars = [] });
        w.LastControlEvent[BlueFront] = -1;
        w.Regions[BlueFront].Controller = Red;
        WithdrawalSystem.Step(w);
        Assert.Equal((OrderKind.Retreat, BlueHome), (w.Formations[3].Order.Kind, w.Formations[3].Order.Target));

        w.Regions[BlueHome].Controller = Red;
        WithdrawalSystem.Step(w);
        Assert.True(w.Formations[3].Destroyed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(15)]
    public void PeaceBetweenTwoOfManyLeavesNobodyStrandedOrFighting(int seed)
    {
        var sim = new Simulator(TestWorlds.Theater, (ulong)seed);
        var w = sim.World;
        sim.Intervene(new Intervention(0, "relation", "varn/drosk", "war", 0));
        for (int hour = 0; hour < 120 * 24; hour++)
        {
            sim.Step();
            foreach (var f in w.Formations)
            {
                if (f.Destroyed) continue;
                Assert.True(f.Retreating || w.CanEnterFreely(f.Country, f.Location), $"{f.Name} is stranded in {w.Regions[f.Location].Name} at hour {hour}.");
            }
            foreach (var b in w.Battles)
            {
                foreach (int a in b.Attackers) Assert.Contains(b.Defenders, d => w.Hostile(w.Formations[a].Country, w.Formations[d].Country));
            }
        }
    }
}
