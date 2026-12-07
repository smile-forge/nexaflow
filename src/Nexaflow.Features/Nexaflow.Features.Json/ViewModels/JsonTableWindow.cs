using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace Nexaflow.Features.Json.ViewModels;

/// <summary>
/// The root array's rows while the whole document is shown as a table: the display list from the first row on, read as a grid's rows.
/// An item the window holds is its <see cref="JsonTableRowDisplayItem"/>; one it has not read yet — a placeholder — is null, which a
/// grid draws as a row still waiting for its item.
/// <para>
/// It holds nothing of its own: an index is the display list's, shifted past the rows above the table, and every change to the list is
/// passed on as the same change to these rows. So the rows the list loads, unloads and replaces as the view moves arrive in the grid
/// as they happen, and a row in view says where in the list the view is.
/// </para>
/// </summary>
public sealed class JsonTableWindow : IList, INotifyCollectionChanged, IDisposable
{
    private readonly ObservableCollection<JsonDisplayItem> _items;

    /// <param name="items">The display list.</param>
    /// <param name="firstRow">Where in it the first row stands — past the root's own row.</param>
    internal JsonTableWindow(ObservableCollection<JsonDisplayItem> items, int firstRow)
    {
        _items   = items;
        FirstRow = firstRow;
        _items.CollectionChanged += OnItemsChanged;
    }

    /// <summary>Where in the display list row 0 stands.</summary>
    public int FirstRow { get; }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => Math.Max(0, _items.Count - FirstRow);

    public object? this[int index]
    {
        get => RowOf(_items[index + FirstRow]);
        set => throw new NotSupportedException();
    }

    public int IndexOf(object? value)
    {
        if (value is not JsonTableRowDisplayItem row) return -1;
        var at = _items.IndexOf(row);
        return at < FirstRow ? -1 : at - FirstRow;
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public void CopyTo(Array array, int index)
    {
        for (var i = 0; i < Count; i++) array.SetValue(this[i], index + i);
    }

    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < Count; i++) yield return this[i];
    }

    public bool IsReadOnly     => true;
    public bool IsFixedSize    => false;
    public bool IsSynchronized => false;
    public object SyncRoot     => this;

    public int  Add(object? value)              => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value)            => throw new NotSupportedException();
    public void RemoveAt(int index)              => throw new NotSupportedException();
    public void Clear()                          => throw new NotSupportedException();

    /// <summary>Lets go of the display list: the rows stop following it.</summary>
    public void Dispose() => _items.CollectionChanged -= OnItemsChanged;

    private static JsonTableRowDisplayItem? RowOf(JsonDisplayItem item) => item as JsonTableRowDisplayItem;

    private static IList Rows(IList? items) => items is null ? Array.Empty<object>() : items.Cast<JsonDisplayItem>().Select(RowOf).ToList();

    /// <summary>The list's change, as the same change to the rows — or a reset where it reaches above the first row.</summary>
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var handler = CollectionChanged;
        if (handler is null) return;

        var start = e.Action switch
        {
            NotifyCollectionChangedAction.Add     => e.NewStartingIndex,
            NotifyCollectionChangedAction.Remove  => e.OldStartingIndex,
            NotifyCollectionChangedAction.Replace => e.NewStartingIndex,
            NotifyCollectionChangedAction.Move    => Math.Min(e.OldStartingIndex, e.NewStartingIndex),
            _                                     => -1,
        };
        if (start < FirstRow)
        {
            handler(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            return;
        }

        handler(this, e.Action switch
        {
            NotifyCollectionChangedAction.Add     => new(NotifyCollectionChangedAction.Add, Rows(e.NewItems), e.NewStartingIndex - FirstRow),
            NotifyCollectionChangedAction.Remove  => new(NotifyCollectionChangedAction.Remove, Rows(e.OldItems), e.OldStartingIndex - FirstRow),
            NotifyCollectionChangedAction.Replace => new(NotifyCollectionChangedAction.Replace, Rows(e.NewItems), Rows(e.OldItems), e.NewStartingIndex - FirstRow),
            _                                     => new(NotifyCollectionChangedAction.Move, Rows(e.NewItems), e.NewStartingIndex - FirstRow, e.OldStartingIndex - FirstRow),
        });
    }
}
