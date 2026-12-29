namespace GeoLab.Simulation.Core;

/// <summary>FNV-1a over canonical state. Independent of .NET's randomized string hashing.</summary>
public struct StateHasher()
{
    private ulong _hash = 14695981039346656037UL;

    public readonly ulong Value => _hash;

    public void Add(long value)
    {
        for (int i = 0; i < 8; i++)
        {
            _hash = (_hash ^ (byte)(value >> (i * 8))) * 1099511628211UL;
        }
    }

    public void Add(bool value) => Add(value ? 1L : 0L);

    public void Add(string text)
    {
        Add(text.Length);
        foreach (char c in text) _hash = (_hash ^ c) * 1099511628211UL;
    }

    public void Add(int[] values)
    {
        Add(values.Length);
        foreach (int v in values) Add(v);
    }

    public void Add(long[] values)
    {
        Add(values.Length);
        foreach (long v in values) Add(v);
    }
}
