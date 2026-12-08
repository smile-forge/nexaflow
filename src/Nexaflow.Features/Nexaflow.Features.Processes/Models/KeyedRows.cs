using System.Collections.ObjectModel;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// A list the refresh tick replaces once a second, kept in place: <see cref="All"/> is reconciled by a stable key, so an item
/// still there keeps its place and an unchanged one its instance, and <see cref="Shown"/> is the part of it a search leaves, in
/// the order asked for. Neither is ever cleared and refilled, so a list over them keeps its scroll and selection.
/// </summary>
public sealed class KeyedRows<T>(Func<T, string> key) where T : class
{
    private Func<T, bool>? _filter;
    private Comparison<T>? _order;

    /// <summary>Every item, in the source's order.</summary>
    public ObservableCollection<T> All { get; } = [];

    /// <summary>The items the filter keeps, in the chosen order.</summary>
    public ObservableCollection<T> Shown { get; } = [];

    public string KeyOf(T item) => key(item);

    /// <summary>Makes <see cref="All"/> hold <paramref name="source"/>, changing only what differs, and shows it again.</summary>
    public void Take(IReadOnlyList<T> source)
    {
        var wanted = source.Select(key).ToHashSet(StringComparer.Ordinal);
        for (var i = All.Count - 1; i >= 0; i--)
            if (!wanted.Contains(key(All[i]))) All.RemoveAt(i);

        for (var i = 0; i < source.Count; i++)
        {
            var item = source[i];
            var k = key(item);
            var at = IndexOf(k, i);
            if (at < 0) { All.Insert(i, item); continue; }
            if (!Equals(All[at], item)) All[at] = item;
            if (at != i) All.Move(at, i);
        }
        while (All.Count > source.Count) All.RemoveAt(All.Count - 1);

        Show();
    }

    /// <summary>Narrows <see cref="Shown"/> to what <paramref name="filter"/> keeps — every item when null.</summary>
    public void Filter(Func<T, bool>? filter)
    {
        _filter = filter;
        Show();
    }

    /// <summary>Orders <see cref="Shown"/> by <paramref name="order"/> — the source's order when null.</summary>
    public void Order(Comparison<T>? order)
    {
        _order = order;
        Show();
    }

    public void Clear()
    {
        All.Clear();
        Shown.Clear();
    }

    private void Show()
    {
        var shown = _filter is null ? All.ToList() : All.Where(_filter).ToList();
        if (_order is not null) shown.Sort(_order);
        Shown.SyncTo(shown);
    }

    private int IndexOf(string k, int from)
    {
        for (var i = from; i < All.Count; i++)
            if (key(All[i]) == k) return i;
        return -1;
    }
}
