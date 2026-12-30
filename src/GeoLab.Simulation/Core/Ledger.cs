using System.Collections;

namespace GeoLab.Simulation.Core;

/// <summary>
/// A fixed-size list that only the simulation can change. A plain array would let the interface
/// alter the world without leaving a recorded intervention.
/// </summary>
public sealed class Ledger<T> : IReadOnlyList<T>
{
    private readonly T[] _items;

    internal Ledger(int size) => _items = new T[size];
    internal Ledger(T[] items) => _items = items;

    public T this[int index]
    {
        get => _items[index];
        internal set => _items[index] = value;
    }

    public int Count => _items.Length;
    internal void Fill(T value) => Array.Fill(_items, value);

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
