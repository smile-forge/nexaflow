using System.Collections;
using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Ast;

/// <summary>
/// The parts of a piece of content — a node's children, or a part's — in the order they were written. A <c>foreach</c> over it makes nothing,
/// and its count and its parts are read without asking an interface. It is boxed only where it is handed on as a list or a sequence — to LINQ,
/// or to a method taking <see cref="IReadOnlyList{T}"/> — so what walks the parts of every piece of a document takes them as this.
///
/// <para>
/// No more than a run's length of parts (<see cref="ContentRuns.RunLength"/>) is held as one array, the piece's own: an array handed to a
/// piece is taken as it is, and a list or a collection expression is copied into one array of exactly its length. More are held as runs
/// (<see cref="ContentRuns"/>), so a list made from another by a change — <see cref="With"/>, <see cref="Spliced"/> — shares every run the
/// change did not reach: what follows a change in the children of a document's top makes again the run the change is in, never the hundred
/// thousand blocks beside it. Nothing changes what a list holds once a piece holds it.
/// </para>
/// </summary>
[CollectionBuilder(typeof(ContentList), nameof(ContentList.Of))]
public readonly struct ContentList<T> : IReadOnlyList<T> where T : class
{
    /// <summary>Nothing, an array of the parts, or the runs they are held in.</summary>
    private readonly object? _held;

    private ContentList(object? held) => _held = held;

    internal ContentList(T[] items) => _held = items.Length == 0 ? null : items.Length <= ContentRuns.RunLength ? items : ContentRuns.Of<T>(items);

    /// <summary>How many parts there are.</summary>
    public int Count => _held is ContentRuns runs ? runs.Count : _held is null ? 0 : Unsafe.As<T[]>(_held).Length;

    /// <summary>Whether there are none.</summary>
    public bool IsEmpty => _held is null;

    /// <summary>How far above the leaves its runs stand — nought for a list held as one array: how many steps reading one part takes.</summary>
    internal int RunHeight => _held is ContentRuns runs ? runs.Height : 0;

    /// <summary>The part at <paramref name="index"/>.</summary>
    public T this[int index] => _held is ContentRuns runs ? ContentRuns.At<T>(runs, index) : (Unsafe.As<T[]?>(_held) ?? [])[index];

    /// <summary>Whether it is the very list <paramref name="other"/> is — what it holds the same, or both empty — as a piece handed back its own parts is.</summary>
    public bool SameArrayAs(ContentList<T> other) => ReferenceEquals(_held, other._held);

    /// <summary>
    /// Whether it holds the very parts <paramref name="other"/> does, in the same order — told without looking at a part where the two share the
    /// run holding it.
    /// </summary>
    public bool HoldsTheSameAs(ContentList<T> other) =>
        ReferenceEquals(_held, other._held)
        || (this.Count == other.Count && ContentRuns.Differing<T>(_held, other._held, 0, this.Count, 0, static _ => false));

    /// <summary>
    /// Tells <paramref name="differs"/>, in order, where among its parts from <paramref name="from"/>, <paramref name="count"/> of them, a part is
    /// not the very part <paramref name="other"/> holds <paramref name="by"/> further on, until it answers false — a run the two share passed
    /// over whole. False where it was stopped.
    /// </summary>
    public bool Differing(ContentList<T> other, int from, int count, int by, Func<int, bool> differs) =>
        ContentRuns.Differing<T>(_held, other._held, from, count, by, differs);

    /// <summary>The same parts but <paramref name="value"/> at <paramref name="index"/> — every run it does not reach shared.</summary>
    public ContentList<T> With(int index, T value)
    {
        if ((uint)index >= (uint)this.Count) throw new ArgumentOutOfRangeException(nameof(index));

        return new(ContentRuns.With(_held!, index, value));
    }

    /// <summary>The same parts but <paramref name="removed"/> at <paramref name="at"/> replaced by <paramref name="inserted"/> — every run it does not reach shared.</summary>
    public ContentList<T> Spliced(int at, int removed, ReadOnlySpan<T> inserted)
    {
        if (at < 0 || removed < 0 || at + removed > this.Count) throw new ArgumentOutOfRangeException(nameof(at));
        if (removed == 0 && inserted.IsEmpty) return this;

        // A short list made shorter or longer is one array, as one made from nothing would be.
        if (_held is not ContentRuns && this.Count - removed + inserted.Length <= ContentRuns.RunLength)
        {
            var items = Unsafe.As<T[]?>(_held) ?? [];
            T[] made = [.. items.AsSpan(0, at), .. inserted, .. items.AsSpan(at + removed)];
            return new(made);
        }

        return new(ContentRuns.Spliced(_held, at, removed, inserted));
    }

    /// <summary>Its parts from <paramref name="from"/>, <paramref name="count"/> of them — every run they fill shared.</summary>
    public ContentList<T> Slice(int from, int count)
    {
        if (from < 0 || count < 0 || from + count > this.Count) throw new ArgumentOutOfRangeException(nameof(from));
        if (from == 0 && count == this.Count) return this;

        return _held is ContentRuns ? new(ContentRuns.Sliced<T>(_held, from, count)) : new(Unsafe.As<T[]>(_held!).AsSpan(from, count).ToArray());
    }

    /// <summary>Its parts followed by those of <paramref name="then"/> — the runs of both shared.</summary>
    public ContentList<T> Concat(ContentList<T> then)
    {
        if (then.IsEmpty) return this;
        if (this.IsEmpty) return then;
        if (_held is not ContentRuns && then._held is not ContentRuns && this.Count + then.Count <= ContentRuns.RunLength)
        {
            T[] both = [.. Unsafe.As<T[]>(_held!), .. Unsafe.As<T[]>(then._held!)];
            return new(both);
        }

        return new(ContentRuns.Concatenated<T>(_held, then._held));
    }

    /// <summary>Its parts, copied into <paramref name="into"/> in order.</summary>
    public void CopyTo(Span<T> into)
    {
        if (into.Length < this.Count) throw new ArgumentException("There is no room for every part.", nameof(into));

        ContentRuns.CopyTo<T>(_held, into);
    }

    /// <summary>Its parts, copied into an array of their own.</summary>
    public T[] ToArray()
    {
        if (_held is null) return [];

        var all = new T[this.Count];
        ContentRuns.CopyTo<T>(_held, all);
        return all;
    }

    /// <summary>What <typeparamref name="TKeeping"/> keeps of all its parts — worked out once for each run and kept with it.</summary>
    internal TKept Kept<TKeeping, TKept>() where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct =>
        ContentRuns.KeptOf<T, TKeeping, TKept>(_held);

    /// <summary>What <typeparamref name="TKeeping"/> keeps of its parts before <paramref name="index"/>.</summary>
    internal TKept KeptBefore<TKeeping, TKept>(int index) where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct =>
        ContentRuns.KeptBefore<T, TKeeping, TKept>(_held, index);

    /// <summary>Where the first of its parts stands for which what <typeparamref name="TKeeping"/> keeps of it and every part before it is <paramref name="reached"/> — its count where none is.</summary>
    internal int FirstReaching<TKeeping, TKept>(Func<TKept, bool> reached) where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct =>
        ContentRuns.FirstReaching<T, TKeeping, TKept>(_held, reached);

    /// <summary>Tells <paramref name="found"/> every part from <paramref name="from"/> on of which what <typeparamref name="TKeeping"/> keeps <paramref name="holds"/>, and where it stands — a run of which it does not passed over whole.</summary>
    internal void Where<TKeeping, TKept>(int from, Func<TKept, bool> holds, Action<int, T> found) where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct =>
        ContentRuns.Where<T, TKeeping, TKept>(_held, 0, from, holds, found);

    /// <summary>
    /// The same parts but each of <paramref name="parts"/> at the place it names — one at a time, every run none reaches shared, or, where they reach
    /// so much of a long list that copying it is cheaper, written into one copy.
    /// </summary>
    public ContentList<T> With(IReadOnlyList<(int At, T Part)> parts)
    {
        if (parts.Count == 0) return this;

        if (this.Count > ContentRuns.RunLength && parts.Count > this.Count / ContentRuns.RunLength)
        {
            var all = this.ToArray();
            foreach (var (at, part) in parts) all[at] = part;
            return all;
        }

        var made = this;
        foreach (var (at, part) in parts) made = made.With(at, part);
        return made;
    }

    /// <summary>What a <c>foreach</c> walks the parts with: a value of its own, made nowhere.</summary>
    public Enumerator GetEnumerator() => new(_held);

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => this.Walked().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.Walked().GetEnumerator();

    /// <summary>Its parts, one after another, for what asks for them as a sequence.</summary>
    private IEnumerable<T> Walked()
    {
        foreach (var part in this) yield return part;
    }

    /// <summary>An array's parts, taken as they are where there are no more than a run's length of them.</summary>
    public static implicit operator ContentList<T>(T[] items) => new(items);

    /// <summary>A list's parts, copied.</summary>
    public static implicit operator ContentList<T>(List<T> items) => new(ContentRuns.Of<T>(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(items)));

    /// <summary>Walks the parts in order: a leaf at a time, each found once, from where the one before it ended.</summary>
    public struct Enumerator
    {
        private readonly ContentRuns? _runs;
        private T[] _leaf;
        private int _at;
        private int _next;

        internal Enumerator(object? held)
        {
            (_runs, _at) = (held as ContentRuns, -1);
            _leaf = _runs is not null ? ContentRuns.LeafAt<T>(_runs, 0, out _) : Unsafe.As<T[]?>(held) ?? [];
            _next = _leaf.Length;
        }

        public readonly T Current => _leaf[_at];

        public bool MoveNext()
        {
            if (++_at < _leaf.Length) return true;
            if (_runs is null || _next >= _runs.Count) return false;

            _leaf = ContentRuns.LeafAt<T>(_runs, _next, out _);
            _next += _leaf.Length;
            _at = 0;
            return true;
        }
    }
}

/// <summary>Makes a <see cref="ContentList{T}"/> of what a collection expression lists.</summary>
public static class ContentList
{
    /// <summary>The parts <paramref name="items"/> lists, copied.</summary>
    public static ContentList<T> Of<T>(ReadOnlySpan<T> items) where T : class => new(items.ToArray());
}
