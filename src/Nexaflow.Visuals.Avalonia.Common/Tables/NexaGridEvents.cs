using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>What a click on a column's header does.</summary>
public enum NexaGridHeaderClick
{
    /// <summary>Orders the rows by the column — the page's sort if it takes <see cref="NexaGrid.SortRequestedEvent"/>, else the grid's.</summary>
    Sort,

    /// <summary>Selects the column, Ctrl and Shift adding to it, where the grid picks out columns.</summary>
    SelectColumn,

    /// <summary>Nothing of the grid's own.</summary>
    None,
}

/// <summary>How a row came to be opened.</summary>
public enum NexaGridActivation
{
    Pointer,
    Keyboard,
    Automation,
}

/// <summary>A header asking for the rows to be ordered by its column. Handled, the page has sorted them; unhandled, the grid does.</summary>
public sealed class NexaGridSortEventArgs(RoutedEvent routedEvent, NexaGridColumn column, ListSortDirection direction)
    : RoutedEventArgs(routedEvent)
{
    public NexaGridColumn Column { get; } = column;

    /// <summary>The way the rows would run: the other way from now, or up the first time.</summary>
    public ListSortDirection Direction { get; } = direction;
}

/// <summary>A row opened — a double-click, Enter, or UI Automation's Invoke.</summary>
public sealed class NexaGridRowEventArgs(RoutedEvent routedEvent, object? item, int index, NexaGridActivation how, KeyModifiers modifiers)
    : RoutedEventArgs(routedEvent)
{
    public object? Item { get; } = item;

    public int Index { get; } = index;

    public NexaGridActivation How { get; } = how;

    public KeyModifiers Modifiers { get; } = modifiers;
}

/// <summary>An edit about to open in a cell; <see cref="Cancel"/> keeps it shut.</summary>
public sealed class NexaGridEditStartingEventArgs(RoutedEvent routedEvent, object? item, NexaGridColumn column)
    : RoutedEventArgs(routedEvent)
{
    public object? Item { get; } = item;

    public NexaGridColumn Column { get; } = column;

    public bool Cancel { get; set; }
}

/// <summary>An edit open in a cell: its editor, for the page to prepare — a file name's base selected, say.</summary>
public sealed class NexaGridEditStartedEventArgs(RoutedEvent routedEvent, object? item, NexaGridColumn column, Control editor)
    : RoutedEventArgs(routedEvent)
{
    public object? Item { get; } = item;

    public NexaGridColumn Column { get; } = column;

    public Control Editor { get; } = editor;
}

/// <summary>
/// An edit ending. Committed, <see cref="Text"/> is what it ends with: setting <see cref="Cancel"/> refuses it and keeps the cell
/// open; marking it handled says the page has written it, else the grid writes it through the column's two-way binding.
/// Cancelled (<see cref="IsCancel"/>), nothing is written.
/// </summary>
public sealed class NexaGridEditEndingEventArgs(RoutedEvent routedEvent, object? item, NexaGridColumn column, string? text, bool isCancel)
    : RoutedEventArgs(routedEvent)
{
    public object? Item { get; } = item;

    public NexaGridColumn Column { get; } = column;

    public string? Text { get; } = text;

    public bool IsCancel { get; } = isCancel;

    public bool Cancel { get; set; }
}

/// <summary>
/// A column dragged — or moved by Ctrl+Shift+arrow — to another place among the columns. Raised before the move; cancel it to
/// keep the column where it was. <see cref="NexaGrid.ColumnMovedEvent"/> follows once it has moved.
/// </summary>
public sealed class NexaGridColumnMoveEventArgs(RoutedEvent routedEvent, NexaGridColumn column, int from, int to)
    : RoutedEventArgs(routedEvent)
{
    public NexaGridColumn Column { get; } = column;

    /// <summary>The column's place before the move.</summary>
    public int From { get; } = from;

    /// <summary>Its place after.</summary>
    public int To { get; } = to;

    public bool Cancel { get; set; }
}

/// <summary>
/// A row dragged — or moved by Alt+arrow — to another place. The grid shows a list it does not own, so the page carries the
/// move out on its data (marking this handled); the list then says it moved, and the grid shows it there, selected as it was.
/// </summary>
public sealed class NexaGridRowMoveEventArgs(RoutedEvent routedEvent, object? item, int from, int to)
    : RoutedEventArgs(routedEvent)
{
    public object? Item { get; } = item;

    /// <summary>The row's index before the move.</summary>
    public int From { get; } = from;

    /// <summary>The index it is to have after it.</summary>
    public int To { get; } = to;
}

/// <summary>
/// A copy has gathered more than its grid's <see cref="NexaGrid.CopyByteLimit"/> and asks whether to go on. Whoever puts the
/// question — the window, which puts every question to the user — gives the answer to come through <see cref="AnswerWith"/>;
/// with nobody to answer, the copy stops and nothing is copied, for a copy cut short at the limit would pass for the whole.
/// </summary>
public sealed class NexaGridCopyLimitEventArgs(RoutedEvent routedEvent, long bytes, long limit, long rowsRead, long rowsSelected)
    : RoutedEventArgs(routedEvent)
{
    /// <summary>How much text the copy holds so far.</summary>
    public long Bytes { get; } = bytes;

    /// <summary>The grid's limit, which <see cref="Bytes"/> has passed.</summary>
    public long Limit { get; } = limit;

    /// <summary>How many of <see cref="RowsSelected"/> the copy has read.</summary>
    public long RowsRead { get; } = rowsRead;

    /// <summary>How many rows the copy goes down.</summary>
    public long RowsSelected { get; } = rowsSelected;

    /// <summary>Whether to go on, once the one asked has said; null while nobody has taken the question.</summary>
    public Task<bool>? Answer { get; private set; }

    /// <summary>Takes the question: the copy waits for <paramref name="answer"/>, and goes on only where it is true.</summary>
    public void AnswerWith(Task<bool> answer)
    {
        Answer = answer;
        Handled = true;
    }
}
