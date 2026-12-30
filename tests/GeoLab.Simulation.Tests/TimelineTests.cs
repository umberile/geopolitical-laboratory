using System.Collections;
using System.Reflection;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Events;
using GeoLab.Simulation.Model;
using GeoLab.Simulation.Timelines;

namespace GeoLab.Simulation.Tests;

public class TimelineTests
{
    private static Experiment Watch(ulong seed, int hours)
    {
        var e = new Experiment(TestWorlds.Theater, seed);
        for (int i = 0; i < hours; i++) e.Step();
        return e;
    }

    private static ulong Plain(ulong seed, long hours, params Intervention[] log) => Simulator.Replay(TestWorlds.Theater, seed, log, hours).StateHash();

    private static string Text(SimEvent e) => System.Text.Json.JsonSerializer.Serialize(e);

    // ---- State ------------------------------------------------------------------------------

    /// <summary>
    /// Changes everything that can change, one thing at a time. Anything the fingerprint or a
    /// checkpoint overlooked would let a reloaded world drift away from the original unnoticed.
    /// </summary>
    [Fact]
    public void NothingIsLeftOutOfAFingerprintOrCheckpoint()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var theater = TestWorlds.Theater with { Headquarters = [new() { Id = "hq", Name = "HQ", ShortName = "HQ", Country = TestWorlds.Theater.Countries[1].Id }] };
        var place = theater.Regions.First(r => r.Owner == theater.Countries[1].Id);
        theater = theater with
        {
            Politics = new() { Treaties = [new() { Name = "Peace", Members = [theater.Countries[0].Id, theater.Countries[1].Id], NonAggression = true }] },
            Alliances = [new() { Name = "League", Members = [theater.Countries[1].Id] }],
            Aircraft = [new() { Id = "plane", Name = "Plane", AirCombat = 100, GroundAttack = 100, RangeKm = 500 }],
            AirWings = [new() { Id = "wing", Name = "Wing", ShortName = "W", Country = place.Owner, Aircraft = "plane", Region = place.Id, Count = 50 }],
        };
        // Fixed when the world is built from its scenario, so there is nothing to save.
        string[] built = ["Region.Links", "World.Depots", "Region.DepotUsers", "Command.Sector", "Command.Objectives", "Country.InitialIndustry", "Country.InitialPersonnel", "Country.SupplyOutput", "Country.EquipmentOutput", "Country.Partners", "Country.PeopleOnMap", "World.UsualOpinion", "World.UsualTension", "World.Friction", "World.TreatyMembers"];
        var sim = new Simulator(theater, 1);
        while (sim.World.Battles.Count == 0 || sim.World.Battles[0].Hours < 5) sim.Step();
        var w = sim.World;
        w.OpenCrises.Add(new Crisis { A = 0, B = 1, StartTick = 3 });
        var start = sim.Capture();
        int tried = 0;
        object[] things = [w, w.Countries[1], w.Regions[1], w.Formations[1], w.Formations[1].Order, w.Battles[0], w.Commands[0], w.Wings[0], w.OpenWars[0], w.OpenCrises[0]];
        for (int k = 0; k < things.Length; k++)
        {
            foreach (var p in things[k].GetType().GetProperties(all))
            {
                string name = $"{things[k].GetType().Name}.{p.Name}";
                bool settable = p.SetMethod is { } set && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
                bool container = p.PropertyType != typeof(string) && p.GetValue(things[k]) is Ledger<int> or Ledger<long> or Array or IList;
                if (built.Contains(name) || p.GetValue(things[k]) is IEnumerable and not string && !container || !settable && !container) continue;
                if (things[k] is World && p.Name is "Countries" or "Regions" or "Connections" or "Formations" or "Commands" or "Battles" or "Ongoing" or "Wings" or "Wars" or "OpenWars" or "Crises" or "OpenCrises") continue;
                object? old = p.GetValue(things[k]);
                if (settable && !container) p.SetValue(things[k], Other(old!));
                else if (settable) p.SetValue(things[k], new[] { 1, 0 });
                else Alter(old!);
                Assert.True(sim.StateHash() != start.Hash, $"{name} is not part of the fingerprint.");

                var altered = sim.Capture();
                var copy = new Simulator(theater, 99);
                copy.Restore(altered, w.Events.All, []);
                Assert.Equal(altered.Hash, copy.StateHash());

                sim.Restore(start, [.. w.Events.All], []);
                Assert.Equal(start.Hash, sim.StateHash());
                (things[5], things[8], things[9]) = (w.Battles[0], w.OpenWars[0], w.OpenCrises[0]); // A restore rebuilds these.
                tried++;
            }
        }
        Assert.InRange(tried, 120, 250);

        static object Other(object value) => value switch
        {
            int n => n > 0 ? n - 1 : n + 1,
            long n => n + 1,
            ulong n => n + 1,
            bool b => !b,
            string s => s + "!",
            Enum e => Enum.ToObject(e.GetType(), Convert.ToInt32(e) == 0 ? 1 : 0),
            _ => throw new NotSupportedException($"The test cannot change a {value.GetType().Name}."),
        };
        static void Alter(object value)
        {
            switch (value)
            {
                case Ledger<int> l: l[^1] = (int)Other(l[^1]); break;
                case Ledger<long> l: l[^1] = (long)Other(l[^1]); break;
                case bool[,] m: m[0, m.GetLength(1) - 1] = !m[0, m.GetLength(1) - 1]; break;
                case int[,] m: m[0, 1]++; break;
                case long[,] m: m[0, 1]++; break;
                case Array a: a.SetValue(Other(a.GetValue(a.Length - 1)!), a.Length - 1); break;
                case List<int> l: l.Add(0); break;
                case List<EventCause> l: l.Add(new EventCause("a", "b", 1)); break;
                default: throw new NotSupportedException($"The test cannot change a {value.GetType().Name}.");
            }
        }
    }

    // ---- Time travel ------------------------------------------------------------------------

    [Fact]
    public void AnyHourCanBeRevisited()
    {
        var e = Watch(2, 40 * 24);
        foreach (int tick in new[] { 500, 0, 1, 23, 24, 25, 959, 960, 333 })
        {
            e.GoTo(tick);
            Assert.Equal(tick, e.Tick);
            Assert.Equal(Plain(2, tick), e.Simulator.StateHash());
        }
        Assert.True(e.Rewound);
        while (e.Rewound) e.Step();
        e.Step();
        Assert.Equal(Plain(2, 961), e.Simulator.StateHash());
        Assert.Equal(961, e.Current.End);
        Assert.Equal(e.Simulator.World.Events.All.Select(Text), e.Current.Events.Select(Text)); // The rewound hours were simulated again, so the objects differ.
        Assert.Throws<ArgumentOutOfRangeException>(() => e.GoTo(962));
        Assert.Throws<ArgumentOutOfRangeException>(() => e.GoTo(-1));
    }

    [Fact]
    public void ChangingThePastStartsANewTimelineAndKeepsTheOld()
    {
        var e = Watch(3, 600);
        var original = e.Current;
        ulong ending = e.Simulator.StateHash();
        e.GoTo(200);
        var branch = e.Intervene("country", "korvia", "supply:fuel", 0);
        Assert.NotNull(branch);
        Assert.Same(branch, e.Current);
        Assert.Equal((original.Id, 200L, 200L), (branch.Parent, branch.BranchTick, branch.End));
        Assert.Null(e.Intervene("country", "korvia", "supply:ammo", 0)); // The branch has no future yet.
        for (int i = 0; i < 400; i++) e.Step();
        Intervention[] log = [new(200, "country", "korvia", "supply:fuel", 0), new(200, "country", "korvia", "supply:ammo", 0)];
        Assert.Equal(log, branch.Interventions);
        Assert.Equal(Plain(3, 600, log), e.Simulator.StateHash());

        Assert.Empty(original.Interventions);
        e.Open(original);
        Assert.Equal((600L, ending), (e.Tick, e.Simulator.StateHash()));
        e.Open(branch);
        e.GoTo(200);
        Assert.Equal(Plain(3, 200, log), e.Simulator.StateHash());
        e.GoTo(199);
        Assert.Equal(Plain(3, 199), e.Simulator.StateHash());
    }

    /// <summary>A branch must not inherit what its parent did after the point where they part.</summary>
    [Fact]
    public void ABranchDoesNotInheritItsParentsFuture()
    {
        var e = Watch(3, 400);
        e.Intervene("country", "korvia", "supply:fuel", 0);
        for (int i = 0; i < 200; i++) e.Step();
        e.GoTo(200);
        var branch = e.Branch();
        Assert.Empty(branch.Interventions);
        Assert.All(branch.Checkpoints, c => Assert.InRange(c.Tick, 0, 200));
        Assert.All(branch.Events, x => Assert.InRange(x.Tick, 0, 200));
        for (int i = 0; i < 400; i++) e.Step();
        Assert.Equal(Plain(3, 600), e.Simulator.StateHash());
    }

    /// <summary>Random use of every operation, checked against a plain replay each time.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NoSequenceOfOperationsCorruptsHistory(int seed)
    {
        var random = new Random(seed);
        var e = Watch((ulong)seed, 50);
        for (int i = 0; i < 120; i++)
        {
            long revision = e.Revision;
            switch (random.Next(9))
            {
                case 0: e.GoTo(random.NextInt64(e.Current.End + 1)); Assert.Equal(revision, e.Revision); break;
                case 1: e.Branch(); Assert.True(e.Revision > revision); break;
                case 2: e.Open(e.Timelines[random.Next(e.Timelines.Count)]); Assert.Equal(revision, e.Revision); break;
                case 3 or 4: e.Intervene("country", "korvia", "warSupport", random.Next(2000, 10_000)); Assert.True(e.Revision > revision); break;
                case 5 when e.Timelines.Count > 1 && e.Timelines[0] != e.Current: e.Delete(e.Timelines[0]); Assert.True(e.Revision > revision); break;
                case 6 when i % 4 == 0: e.StartOver((ulong)random.Next(100)); Assert.True(e.Revision > revision); break;
                case 7: e = SaveFile.Decode(SaveFile.Encode(e)); break;
                default: for (int n = random.Next(1, 60); n > 0; n--) e.Step(); break;
            }
            Assert.Equal(Simulator.Replay(TestWorlds.Theater, e.Current.Seed, e.Current.Interventions, e.Tick).StateHash(), e.Simulator.StateHash());
        }
    }

    [Fact]
    public void OnlyRealChangesCountAsUnsavedWork()
    {
        var e = Watch(1, 10);
        long before = e.Revision;
        e.Rename(e.Current, e.Current.Name);
        e.GoTo(2);
        e.Step();
        Assert.Equal(before, e.Revision);
        e.Rename(e.Current, "Other");
        Assert.True(e.Revision > before);
    }

    [Fact]
    public void ACheckpointThatDoesNotMatchIsRefused()
    {
        var sim = new Simulator(TestWorlds.Theater, 1);
        sim.Run(100);
        var good = sim.Capture();
        var bad = new Checkpoint(good.Tick, good.Hash + 1, good.Events, good.Interventions, good.State);
        sim.Restore(good, sim.World.Events.All, sim.InterventionLog); // Its own live lists are allowed.
        Assert.Equal(good.Hash, sim.StateHash());
        Assert.Throws<InvalidDataException>(() => sim.Restore(bad, sim.World.Events.All, []));
    }

    [Fact]
    public void ARefusedChangeDoesNotStartATimeline()
    {
        var e = Watch(1, 100);
        e.GoTo(50);
        Assert.Throws<ArgumentException>(() => e.Intervene("country", "korvia", "supply:fuel", -1));
        Assert.Throws<ArgumentException>(() => e.Intervene("country", "nowhere", "supply:fuel", 1));
        Assert.Single(e.Timelines);
        Assert.Equal(Plain(1, 50), e.Simulator.StateHash());
    }

    [Fact]
    public void BranchesSurviveTheLossOfTheirParent()
    {
        var e = Watch(4, 300);
        var original = e.Current;
        e.GoTo(150);
        var branch = e.Branch("  Second\tthoughts ");
        Assert.Equal("Secondthoughts", branch.Name);
        Assert.Throws<ArgumentException>(() => e.Delete(branch));
        e.Delete(original);
        Assert.Throws<ArgumentException>(() => e.Open(original));
        e.GoTo(30);
        for (int i = 0; i < 270; i++) e.Step();
        Assert.Equal(Plain(4, 300), e.Simulator.StateHash());
        e.Rename(branch, " ");
        Assert.Equal("Secondthoughts", branch.Name);
        e.Rename(branch, new string('x', 200));
        Assert.Equal(Experiment.NameLimit, branch.Name.Length);
    }

    [Fact]
    public void StartingOverKeepsEarlierTimelines()
    {
        var e = Watch(1, 200);
        var first = e.Current;
        var second = e.StartOver(2);
        Assert.Equal((0L, 2UL), (e.Tick, e.Simulator.World.Seed));
        for (int i = 0; i < 200; i++) e.Step();
        Assert.Equal(Plain(2, 200), e.Simulator.StateHash());
        e.Open(first);
        Assert.Equal(Plain(1, 200), e.Simulator.StateHash());
        e.Open(second);
        Assert.Equal(Plain(2, 200), e.Simulator.StateHash());
    }

    [Fact]
    public void LongHistoriesKeepALimitedNumberOfCheckpoints()
    {
        var e = Watch(5, 400 * 24);
        Assert.InRange(e.Current.Checkpoints.Count, Timeline.CheckpointLimit / 2, Timeline.CheckpointLimit);
        Assert.Equal(0, e.Current.Checkpoints[0].Tick);
        Assert.All(e.Current.Checkpoints, c => Assert.Equal(0, c.Tick % e.Current.Interval));
        e.GoTo(5000);
        Assert.Equal(Plain(5, 5000), e.Simulator.StateHash());
    }

    // ---- Comparison -------------------------------------------------------------------------

    [Fact]
    public void ComparingFindsWhereAndWhenTimelinesPart()
    {
        var e = Watch(3, 240);
        var original = e.Current;
        e.GoTo(120);
        var branch = e.Branch();
        Assert.Null(Comparison.With(e, original)!.FirstDifference);
        e.Intervene("country", "korvia", "supply:fuel", 0);
        e.Intervene("country", "korvia", "supply:ammo", 0);
        for (int i = 0; i < 120; i++) e.Step();
        Assert.Equal(120, Comparison.With(e, original)!.FirstDifference);
        for (int i = 0; i < 1760; i++) e.Step();
        Assert.Null(Comparison.With(e, original)); // The original has not been run this far.

        e.Open(original);
        while (e.Tick < 2000 && Comparison.With(e, branch)!.DifferentRegions.Count == 0) for (int i = 0; i < 40; i++) e.Step();
        ulong before = e.Simulator.StateHash();
        var c = Comparison.With(e, branch)!;
        Assert.Equal(before, e.Simulator.StateHash());
        var there = Simulator.Replay(TestWorlds.Theater, 3, branch.Interventions, e.Tick).World;
        Assert.NotEmpty(c.DifferentRegions);
        foreach (var r in e.Simulator.World.Regions)
        {
            Assert.Equal(there.Regions[r.Index].Controller, c.ControllersThere[r.Index]);
            Assert.Equal(there.Regions[r.Index].Controller != r.Controller, c.DifferentRegions.Contains(r.Index));
        }
        var here = e.Simulator.World;
        foreach (var n in c.Countries)
        {
            Assert.Equal((here.Regions.Count(r => r.Controller == n.Country), there.Regions.Count(r => r.Controller == n.Country)), (n.RegionsHere, n.RegionsThere));
            Assert.Equal((here.Countries[n.Country].Casualties, there.Countries[n.Country].Casualties), (n.CasualtiesHere, n.CasualtiesThere));
            Assert.Equal((Alive(here, n.Country), Alive(there, n.Country)), (n.FormationsHere, n.FormationsThere));
        }
        static int Alive(World w, int country) => w.Formations.Count(f => f.Country == country && !f.Destroyed);
    }

    /// <summary>Events that the next hour will bring are not yet a difference.</summary>
    [Fact]
    public void IdenticalWorldsAreNeverReportedAsDifferent()
    {
        var e = Watch(3, 240);
        var original = e.Current;
        for (int hour = 0; hour <= 240; hour += hour < 30 ? 1 : 15)
        {
            e.Open(original);
            e.GoTo(hour);
            var branch = e.Branch();
            Assert.Null(Comparison.With(e, original)!.FirstDifference);
            e.Open(original);
            e.Delete(branch);
        }
        e.StartOver(3); // The same luck, recorded separately.
        for (int i = 0; i < 240; i++) e.Step();
        Assert.Null(Comparison.With(e, original)!.FirstDifference);
    }

    // ---- Save files -------------------------------------------------------------------------

    /// <summary>The milestone's main promise: saving and reloading changes nothing, at any moment.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(11)]
    public void ASavedAndReloadedRunMatchesOneThatWasNeverInterrupted(int seed)
    {
        var whole = Watch((ulong)seed, 0);
        var broken = Watch((ulong)seed, 0);
        for (int hour = 0; hour < 40 * 24; hour++)
        {
            if (hour % 171 == 100)
            {
                whole.Intervene("formation", "1-arm", "organization", 3000 + hour);
                broken.Intervene("formation", "1-arm", "organization", 3000 + hour);
            }
            if (hour % 37 == 0 || hour % 171 == 100) broken = SaveFile.Decode(SaveFile.Encode(broken));
            whole.Step();
            broken.Step();
            Assert.True(whole.Simulator.StateHash() == broken.Simulator.StateHash(), $"The reloaded world differs at hour {hour}.");
        }
        broken.GoTo(400);
        whole.GoTo(400);
        Assert.Equal(whole.Simulator.StateHash(), broken.Simulator.StateHash());
    }

    [Fact]
    public void ASaveKeepsEveryTimelineAndTheHourBeingWatched()
    {
        var e = Watch(3, 400);
        e.GoTo(200);
        e.Intervene("relation", "varn/drosk", "war", 0);
        for (int i = 0; i < 100; i++) e.Step();
        e.Branch("Third");
        e.StartOver(8);
        for (int i = 0; i < 50; i++) e.Step();
        e.Open(e.Timelines[1]);
        e.GoTo(20);

        var copy = SaveFile.Decode(SaveFile.Encode(e));
        Assert.Equal((e.Tick, e.Current.Id, e.Simulator.StateHash()), (copy.Tick, copy.Current.Id, copy.Simulator.StateHash()));
        Assert.Equal(e.Timelines.Select(t => (t.Id, t.Name, t.Seed, t.Parent, t.BranchTick, t.End, t.Interval)),
            copy.Timelines.Select(t => (t.Id, t.Name, t.Seed, t.Parent, t.BranchTick, t.End, t.Interval)));
        for (int i = 0; i < e.Timelines.Count; i++)
        {
            Assert.Equal(e.Timelines[i].Interventions, copy.Timelines[i].Interventions);
            long end = e.Timelines[i].End;
            Assert.Equal(e.Visit(e.Timelines[i], end).StateHash(), copy.Visit(copy.Timelines[i], end).StateHash());
        }
        // Branches still share their past instead of each carrying a copy.
        Assert.Same(copy.Timelines[0].Events[0], copy.Timelines[1].Events[0]);
        Assert.Equal(SaveFile.Encode(e), SaveFile.Encode(copy));
        Assert.NotEqual(e.Branch().Id, e.Timelines[0].Id);
    }

    [Fact]
    public void DamagedSavesAreRefusedWithoutCrashing()
    {
        var e = Watch(1, 72);
        byte[] good = SaveFile.Encode(e);
        var random = new Random(1);
        for (int i = 0; i < 400; i++)
        {
            byte[] bad = [.. good];
            if (i % 4 == 0) Array.Resize(ref bad, random.Next(good.Length));
            else bad[i < 200 ? i % 120 : random.Next(good.Length)] ^= (byte)random.Next(1, 256);
            try
            {
                // A changed name in the summary is harmless. Everything else must be noticed.
                Assert.Equal(e.Simulator.StateHash(), SaveFile.Decode(bad).Simulator.StateHash());
            }
            catch (SaveException problem)
            {
                Assert.NotEmpty(problem.Message);
            }
        }
        Assert.Throws<SaveException>(() => SaveFile.Decode([]));
        Assert.Throws<SaveException>(() => SaveFile.Decode("hello"u8.ToArray()));
    }

    /// <summary>Damage inside a timeline that is not open would otherwise go unnoticed.</summary>
    [Fact]
    public void AnAlteredBodyFailsItsChecksum()
    {
        var e = Watch(1, 24);
        var twin = SaveFile.Decode(SaveFile.Encode(e));
        twin.Rename(twin.Current, "Originel");
        byte[] real = SaveFile.Encode(e), altered = SaveFile.Encode(twin);
        // Both files begin with the same fields, then a 32-byte checksum. Put the real one in the altered file.
        int at = Enumerable.Range(0, real.Length - 32).First(i => real.AsSpan(i, 32).SequenceEqual(Checksum(real)));
        Checksum(real).CopyTo(altered.AsSpan(at));
        Assert.Contains("damaged", Assert.Throws<SaveException>(() => SaveFile.Decode(altered)).Message);

        static byte[] Checksum(byte[] save)
        {
            var s = new ReadStream(save[8..]);
            s.Int(0); s.Int(0); s.Text(""); s.Text(""); s.Text(""); s.Int(0);
            return s.Bytes();
        }
    }

    [Fact]
    public void ASaveThatAsksForAnEndlessSimulationIsRefused()
    {
        var e = Watch(1, 24);
        e.Current.End = 1_000_000_000_000;
        Assert.Throws<SaveException>(() => SaveFile.Decode(SaveFile.Encode(e)));
    }

    [Fact]
    public void SavesFromOtherRulesOrFormatsSayWhy()
    {
        byte[] save = SaveFile.Encode(Watch(1, 1));
        byte[] newerFormat = [.. save], olderRules = [.. save];
        newerFormat[8] = (SaveFile.Format + 1) * 2;
        olderRules[9] = 0;
        Assert.Contains("format", Assert.Throws<SaveException>(() => SaveFile.Decode(newerFormat)).Message);
        Assert.Contains("rules have changed", Assert.Throws<SaveException>(() => SaveFile.Decode(olderRules)).Message);
    }

    [Fact]
    public void SavingReplacesTheOldFileAndLeavesNothingBehind()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "save-test"), path = Path.Combine(folder, "war" + SaveFile.Extension);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        var e = Watch(1, 30);
        SaveFile.Write(path, e);
        for (int i = 0; i < 30; i++) e.Step();
        SaveFile.Write(path, e);
        Assert.Equal([path], Directory.GetFiles(folder));
        Assert.Equal(e.Simulator.StateHash(), SaveFile.Read(path).Simulator.StateHash());
        Assert.Equal(new SaveSummary("The Sarn Theater", "3 May 2000", "Original", 1, Simulator.Version), SaveFile.ReadSummary(path));
        Directory.Delete(folder, true);
    }
}
