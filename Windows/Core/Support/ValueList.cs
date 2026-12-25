using System.Collections;
using System.Runtime.CompilerServices;

namespace Kitte.Core.Support;

/// <summary>A list that is compared by what is in it and never changes: what
/// a Swift array is inside a struct. Records hold their lists in one, so that
/// two equal records are equal.</summary>
[CollectionBuilder(typeof(ValueList), nameof(ValueList.Create))]
public sealed class ValueList<T> : IReadOnlyList<T>, IEquatable<ValueList<T>>
{
    public static readonly ValueList<T> Empty = new([]);
    private readonly T[] items;

    internal ValueList(T[] items) => this.items = items;

    public T this[int index] => items[index];
    public T this[Index index] => items[index];
    public int Count => items.Length;
    public bool IsEmpty => items.Length == 0;
    public ReadOnlySpan<T> AsSpan() => items;

    /// <summary>A new list with one more at the end.</summary>
    public ValueList<T> Adding(T item) => new([.. items, item]);
    public ValueList<T> Adding(IEnumerable<T> more) => new([.. items, .. more]);

    public bool Equals(ValueList<T>? other) =>
        other is not null && (ReferenceEquals(this, other) || items.AsSpan().SequenceEqual(other.items, EqualityComparer<T>.Default));
    public override bool Equals(object? obj) => Equals(obj as ValueList<T>);
    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var i in items) h.Add(i);
        return h.ToHashCode();
    }
    public static bool operator ==(ValueList<T>? a, ValueList<T>? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(ValueList<T>? a, ValueList<T>? b) => !(a == b);

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
    public override string ToString() => "[" + string.Join(", ", items) + "]";

    public static implicit operator ValueList<T>(T[] items) => new([.. items]);
    public static implicit operator ValueList<T>(List<T> items) => new([.. items]);
}

public static class ValueList
{
    public static ValueList<T> Create<T>(ReadOnlySpan<T> items) => items.IsEmpty ? ValueList<T>.Empty : new(items.ToArray());
    public static ValueList<T> ToValueList<T>(this IEnumerable<T> items) => items as ValueList<T> ?? new([.. items]);
}
