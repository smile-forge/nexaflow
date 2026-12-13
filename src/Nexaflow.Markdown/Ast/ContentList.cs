using System.Collections;
using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Ast;

/// <summary>
/// The parts of a piece of content — a node's children, or a part's — in the order they were written: the piece's own array, read as it is.
/// A <c>foreach</c> over it makes nothing, and its count and its parts are read without asking an interface. It is boxed only where it is
/// handed on as a list or a sequence — to LINQ, or to a method taking <see cref="IReadOnlyList{T}"/> — so what walks the parts of every piece
/// of a document takes them as this.
///
/// <para>
/// The array is the piece's: nothing changes it once a piece holds it, so a piece made from another's parts shares them, an array handed
/// to a piece is taken as it is, and a list or a collection expression is copied into one array of exactly its length.
/// </para>
/// </summary>
[CollectionBuilder(typeof(ContentList), nameof(ContentList.Of))]
public readonly struct ContentList<T> : IReadOnlyList<T> where T : class
{
    private readonly T[]? _items;

    internal ContentList(T[] items) => _items = items.Length == 0 ? null : items;

    /// <summary>How many parts there are.</summary>
    public int Count => _items?.Length ?? 0;

    /// <summary>Whether there are none.</summary>
    public bool IsEmpty => _items is null;

    /// <summary>The part at <paramref name="index"/>.</summary>
    public T this[int index] => (_items ?? [])[index];

    /// <summary>The parts, read where they are held.</summary>
    public ReadOnlySpan<T> AsSpan() => _items;

    /// <summary>Whether it is the very list <paramref name="other"/> is — the same array, or both empty — as a piece handed back its own parts is.</summary>
    public bool SameArrayAs(ContentList<T> other) => ReferenceEquals(_items, other._items);

    /// <summary>What a <c>foreach</c> walks the parts with: a value of its own, made nowhere.</summary>
    public Enumerator GetEnumerator() => new(_items ?? []);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)(_items ?? [])).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => (_items ?? []).GetEnumerator();

    /// <summary>An array's parts, taken as they are: the piece handed them holds the array.</summary>
    public static implicit operator ContentList<T>(T[] items) => new(items);

    /// <summary>A list's parts, copied into an array of exactly their number.</summary>
    public static implicit operator ContentList<T>(List<T> items) => new([.. items]);

    /// <summary>Walks the parts in order.</summary>
    public struct Enumerator(T[] items)
    {
        private int _at = -1;

        public readonly T Current => items[_at];

        public bool MoveNext() => ++_at < items.Length;
    }
}

/// <summary>Makes a <see cref="ContentList{T}"/> of what a collection expression lists.</summary>
public static class ContentList
{
    /// <summary>The parts <paramref name="items"/> lists, copied into an array of exactly their number.</summary>
    public static ContentList<T> Of<T>(ReadOnlySpan<T> items) where T : class => new(items.ToArray());
}
