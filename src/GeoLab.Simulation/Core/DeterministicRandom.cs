namespace GeoLab.Simulation.Core;

/// <summary>Independent purposes for random numbers. Never renumber: it changes every replay.</summary>
public enum RandomStream
{
    IntelNoise = 1,
    DeepReconnaissance = 2,
    AttackFriction = 3,
    DefenseFriction = 4,
    Incident = 5,
    IncidentKind = 6,
    CrisisPosture = 7,
    AllianceDecision = 8,
    StrategicEstimate = 9,
    NewGovernment = 10,
    AirLuck = 11,
}

/// <summary>
/// Counter-based random numbers. A value depends only on the seed, stream, tick and entities,
/// never on how many numbers were drawn before it. There is no generator state to save, and an
/// intervention in one place cannot reshuffle luck somewhere unrelated.
/// </summary>
public readonly struct DeterministicRandom(ulong seed)
{
    public ulong Sample(RandomStream stream, long tick, int a, int b = 0)
    {
        ulong x = Mix(seed + 0x9E3779B97F4A7C15UL);
        x = Mix(x ^ (ulong)stream * 0xD6E8FEB86659FD93UL);
        x = Mix(x ^ (ulong)tick * 0xA0761D6478BD642FUL);
        x = Mix(x ^ (((ulong)(uint)a << 32) | (uint)b));
        return x;
    }

    /// <summary>Uniform integer in [low, high], both inclusive.</summary>
    public int Range(RandomStream stream, long tick, int a, int b, int low, int high)
    {
        ulong span = (ulong)(high - (long)low + 1);
        ulong scaled = Math.BigMul(Sample(stream, tick, a, b), span, out _);
        return (int)(low + (long)scaled);
    }

    private static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
