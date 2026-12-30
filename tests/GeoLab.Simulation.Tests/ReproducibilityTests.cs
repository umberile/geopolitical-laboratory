using System.Reflection;
using GeoLab.Simulation.Core;
using GeoLab.Simulation.Model;

namespace GeoLab.Simulation.Tests;

public class ReproducibilityTests
{
    [Fact]
    public void SameSeedGivesTheSameWorldEveryHour()
    {
        var first = new Simulator(TestWorlds.Theater, 7);
        var second = new Simulator(TestWorlds.Theater, 7);
        for (int hour = 0; hour < 60 * 24; hour++)
        {
            Assert.True(first.StateHash() == second.StateHash(), $"Worlds differ at hour {hour}.");
            first.Step();
            second.Step();
        }
    }

    /// <summary>
    /// Guards replays across machines and versions. If a deliberate rule or scenario change breaks
    /// this, raise Simulator.Version and record the new value. If nothing was meant to change, it is a bug.
    /// </summary>
    [Fact]
    public void KnownRunMatchesItsRecordedFingerprint()
    {
        var sim = new Simulator(TestWorlds.Theater, 1);
        sim.Run(90 * 24);
        Assert.Equal("FC7CCF56E28C3EDF", sim.StateHash().ToString("X16"));
    }

    [Fact]
    public void DifferentSeedsGiveDifferentHistories()
    {
        var hashes = Enumerable.Range(1, 8).Select(seed =>
        {
            var sim = new Simulator(TestWorlds.Theater, (ulong)seed);
            sim.Run(20 * 24);
            return sim.World.Events.Hash;
        });
        Assert.Equal(8, hashes.Distinct().Count());
    }

    [Fact]
    public void ReplayingRecordedInterventionsRebuildsTheSameWorld()
    {
        var original = new Simulator(TestWorlds.Theater, 3);
        original.Run(100);
        original.Intervene(new Intervention(100, "country", "korvia", "supply:fuel", 0));
        original.Intervene(new Intervention(100, "formation", "1-arm", "organization", 2000));
        original.Run(150);
        original.Intervene(new Intervention(250, "relation", "varn/drosk", "war", 0));
        original.Run(250);

        var replay = Simulator.Replay(TestWorlds.Theater, 3, original.InterventionLog, 500);
        Assert.Equal(original.StateHash(), replay.StateHash());
        Assert.Equal(original.InterventionLog, replay.InterventionLog);

        var untouched = new Simulator(TestWorlds.Theater, 3);
        untouched.Run(500);
        Assert.NotEqual(original.StateHash(), untouched.StateHash());
    }

    [Fact]
    public void RandomValuesDependOnlyOnTheirKeys()
    {
        var random = new DeterministicRandom(42);
        ulong expected = random.Sample(RandomStream.IntelNoise, 10, 1, 2);
        random.Sample(RandomStream.AttackFriction, 10, 1, 2);
        Assert.Equal(expected, new DeterministicRandom(42).Sample(RandomStream.IntelNoise, 10, 1, 2));
        Assert.NotEqual(expected, random.Sample(RandomStream.IntelNoise, 10, 2, 1));

        var rolls = Enumerable.Range(0, 20_000).Select(i => random.Range(RandomStream.IntelNoise, i, 0, 0, -3, 3)).ToList();
        Assert.Equal(-3, rolls.Min());
        Assert.Equal(3, rolls.Max());
        Assert.All(rolls.GroupBy(r => r), g => Assert.InRange(g.Count(), 2500, 3200));
    }

    /// <summary>
    /// Floating point can differ between processors and compilers, so none is allowed. This reads
    /// the compiled instructions, because a value can exist without any variable declaring it.
    /// </summary>
    [Fact]
    public void SimulationUsesNoFloatingPoint()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var found = new List<string>();
        int checkedMethods = 0;
        foreach (var type in typeof(Simulator).Assembly.GetTypes())
        {
            found.AddRange(type.GetFields(all).Where(f => IsFloating(f.FieldType)).Select(f => $"{type.Name}.{f.Name}"));
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                checkedMethods++;
                if (Instructions.UseFloatingPoint(method)) found.Add($"{type.Name}.{method.Name}");
            }
        }
        Assert.Empty(found);
        Assert.True(checkedMethods > 500);
    }

    [Fact]
    public void TheFloatingPointCheckNoticesHiddenArithmetic()
    {
        static long Hidden(long value, long bps) => (long)(value * (bps / 10_000.0));
        static long Whole(long value, long bps) => value * bps / 10_000;
        Assert.True(Instructions.UseFloatingPoint(((Func<long, long, long>)Hidden).Method));
        Assert.False(Instructions.UseFloatingPoint(((Func<long, long, long>)Whole).Method));
    }

    internal static bool IsFloating(Type type) =>
        type == typeof(float) || type == typeof(double) || type == typeof(Half) || type == typeof(decimal) ||
        type.HasElementType && IsFloating(type.GetElementType()!) || type.IsGenericType && type.GetGenericArguments().Any(IsFloating);

    /// <summary>Outside code may look at the world but must not be able to change it unrecorded.</summary>
    [Fact]
    public void TheWorldCannotBeChangedFromOutside()
    {
        Type[] state = [typeof(World), typeof(Country), typeof(Region), typeof(Connection), typeof(Formation), typeof(Order), typeof(Battle), typeof(Events.SimEvent), typeof(Events.EventLog)];
        var open = new List<string>();
        foreach (var type in state)
        {
            foreach (var p in type.GetProperties())
            {
                bool mutable = p.PropertyType.IsArray || p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>);
                bool settable = p.SetMethod is { IsPublic: true } set &&
                    !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit));
                if (mutable || settable) open.Add($"{type.Name}.{p.Name}");
            }
            open.AddRange(type.GetFields().Where(f => !f.IsLiteral && !f.IsInitOnly).Select(f => $"{type.Name}.{f.Name}"));
        }
        Assert.Empty(open);
    }

    [Fact]
    public void SimulationDependsOnNothingButTheRuntime()
    {
        var references = typeof(Simulator).Assembly.GetReferencedAssemblies().Select(a => a.Name!);
        Assert.All(references, name => Assert.StartsWith("System.", name));
    }
}
