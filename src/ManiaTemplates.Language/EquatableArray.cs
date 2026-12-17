using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace ManiaTemplates.Language;

/// <summary>An immutable list compared by its items, so a pipeline step with an unchanged list is not run again.</summary>
internal readonly struct EquatableArray<T>(IReadOnlyList<T> items) : IEquatable<EquatableArray<T>>, IReadOnlyList<T>
{
    private readonly IReadOnlyList<T> _items = items;

    private IReadOnlyList<T> Items => _items ?? Array.Empty<T>();

    public int Count => Items.Count;

    public T this[int index] => Items[index];

    public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        var hash = 17;
        foreach (var item in Items)
        {
            hash = (hash * 31) + (item?.GetHashCode() ?? 0);
        }

        return hash;
    }

    public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
