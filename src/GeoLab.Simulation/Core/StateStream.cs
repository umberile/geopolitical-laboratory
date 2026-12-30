using System.Text;

namespace GeoLab.Simulation.Core;

/// <summary>
/// One pass over the world's state. Hashing, saving and loading all make the same pass, so a value
/// that is part of one is part of all three. Each method takes the current value and returns the
/// one to keep, which differs only when loading.
/// </summary>
internal abstract class StateStream
{
    public virtual bool Loading => false;
    public abstract long Number(long value);
    public abstract string Text(string value);

    public int Int(int value) => checked((int)Number(value));
    public bool Flag(bool value) => Number(value ? 1 : 0) != 0;

    /// <summary>An index into a list, or -1 for none. Loading refuses one that points nowhere.</summary>
    public int Index(int value, int count)
    {
        int index = Int(value);
        return index >= -1 && index < count ? index : throw new InvalidDataException($"The saved state points at item {index} of {count}.");
    }

    public T Enum<T>(T value) where T : struct, Enum
    {
        var result = (T)System.Enum.ToObject(typeof(T), Int(Convert.ToInt32(value)));
        return System.Enum.IsDefined(result) ? result : throw new InvalidDataException($"The saved state has an unknown {typeof(T).Name}.");
    }

    public void Each(Ledger<int> values)
    {
        for (int i = 0; i < values.Count; i++) values[i] = Int(values[i]);
    }

    public void Each(Ledger<long> values)
    {
        for (int i = 0; i < values.Count; i++) values[i] = Number(values[i]);
    }

    public void Each(int[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = Int(values[i]);
    }

    public void Each(long[] values)
    {
        for (int i = 0; i < values.Length; i++) values[i] = Number(values[i]);
    }

    /// <summary>
    /// A list in which long stretches are usually equal, stored as stretches. What a country knows
    /// about every region of a large map is mostly nothing, and should cost almost nothing.
    /// </summary>
    public void Runs(int count, Func<int, long> get, Action<int, long> set)
    {
        for (int i = 0; i < count;)
        {
            long value = Loading ? 0 : get(i);
            int run = 1;
            while (!Loading && i + run < count && get(i + run) == value) run++;
            run = Int(run);
            value = Number(value);
            if (run < 1 || run > count - i) throw new InvalidDataException($"The saved state has a stretch of {run} where {count - i} items are left.");
            for (; Loading && run > 0; run--) set(i++, value);
            i += run;
        }
    }

    public void Runs(Ledger<long> values) => Runs(values.Count, i => values[i], (i, v) => values[i] = v);
    public void Runs(Ledger<int> values) => Runs(values.Count, i => values[i], (i, v) => values[i] = checked((int)v));

    /// <summary>A list whose length can change. Entries are indices into a list of the given size.</summary>
    public IReadOnlyList<int> Indices(IReadOnlyList<int> values, int count)
    {
        values = Numbers(values);
        if (Loading) foreach (int index in values) if (index < 0 || index >= count) throw new InvalidDataException($"The saved state points at item {index} of {count}.");
        return values;
    }

    /// <summary>A list of plain numbers whose length can change.</summary>
    public IReadOnlyList<int> Numbers(IReadOnlyList<int> values)
    {
        int length = Length(values.Count);
        if (!Loading)
        {
            for (int i = 0; i < length; i++) Int(values[i]);
            return values;
        }
        // Grown as it is read, so that a false length cannot claim memory for nothing.
        var result = new List<int>();
        for (int i = 0; i < length; i++) result.Add(Int(0));
        return result.ToArray();
    }

    public virtual int Length(int value) => Int(value);
}

internal sealed class HashStream : StateStream
{
    private StateHasher _hasher = new();
    public ulong Value => _hasher.Value;

    public override long Number(long value)
    {
        _hasher.Add(value);
        return value;
    }

    public override string Text(string value)
    {
        _hasher.Add(value);
        return value;
    }
}

internal sealed class WriteStream : StateStream
{
    private readonly MemoryStream _bytes = new();
    private readonly BinaryWriter _writer;

    public WriteStream() => _writer = new BinaryWriter(_bytes, Encoding.UTF8);

    public byte[] ToArray() => _bytes.ToArray();

    public void Bytes(byte[] value)
    {
        Int(value.Length);
        _writer.Write(value);
    }

    public override long Number(long value)
    {
        // Small numbers of either sign take one byte.
        _writer.Write7BitEncodedInt64((value << 1) ^ (value >> 63));
        return value;
    }

    public override string Text(string value)
    {
        _writer.Write(value);
        return value;
    }
}

internal sealed class ReadStream(byte[] bytes) : StateStream
{
    private readonly BinaryReader _reader = new(new MemoryStream(bytes), Encoding.UTF8);

    public override bool Loading => true;
    public bool AtEnd => _reader.BaseStream.Position == _reader.BaseStream.Length;

    public override long Number(long value)
    {
        long coded = _reader.Read7BitEncodedInt64();
        return (long)((ulong)coded >> 1) ^ -(coded & 1);
    }

    public override string Text(string value) => _reader.ReadString();

    /// <summary>Every entry takes at least one byte, so a longer list than that is damage.</summary>
    public override int Length(int value)
    {
        int length = Int(value);
        long left = _reader.BaseStream.Length - _reader.BaseStream.Position;
        return length >= 0 && length <= left ? length : throw new InvalidDataException("The saved state has an impossible length.");
    }

    public byte[] Bytes()
    {
        int length = Length(0);
        return _reader.ReadBytes(length);
    }
}
