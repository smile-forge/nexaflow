using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

public partial class NexaGrid
{
    public static readonly RoutedEvent<NexaGridEditStartingEventArgs> CellEditStartingEvent =
        RoutedEvent.Register<NexaGrid, NexaGridEditStartingEventArgs>(nameof(CellEditStarting), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<NexaGridEditStartedEventArgs> CellEditStartedEvent =
        RoutedEvent.Register<NexaGrid, NexaGridEditStartedEventArgs>(nameof(CellEditStarted), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<NexaGridEditEndingEventArgs> CellEditEndingEvent =
        RoutedEvent.Register<NexaGrid, NexaGridEditEndingEventArgs>(nameof(CellEditEnding), RoutingStrategies.Bubble);

    private NexaGridCell? _editing;
    private bool _ending;

    /// <summary>An edit about to open; cancel it to keep the cell shut.</summary>
    public event EventHandler<NexaGridEditStartingEventArgs>? CellEditStarting
    {
        add => AddHandler(CellEditStartingEvent, value);
        remove => RemoveHandler(CellEditStartingEvent, value);
    }

    /// <summary>An edit open, with its editor in place and focused.</summary>
    public event EventHandler<NexaGridEditStartedEventArgs>? CellEditStarted
    {
        add => AddHandler(CellEditStartedEvent, value);
        remove => RemoveHandler(CellEditStartedEvent, value);
    }

    /// <summary>An edit committed or cancelled — the page writes a committed one itself, or leaves it to a two-way column.</summary>
    public event EventHandler<NexaGridEditEndingEventArgs>? CellEditEnding
    {
        add => AddHandler(CellEditEndingEvent, value);
        remove => RemoveHandler(CellEditEndingEvent, value);
    }

    /// <summary>The cell open for editing, if one is.</summary>
    public NexaGridCell? EditingCell => _editing;

    private bool CanEdit(NexaGridColumn column) => !IsReadOnly && column.IsEditable;

    /// <summary>
    /// Opens the cell the keyboard is in for editing — in a grid of rows, the current row's cell in the column the keyboard last
    /// stood in, or its first editable one.
    /// </summary>
    public bool BeginEdit()
    {
        var current = _selection.Current;
        if (current.Row < 0) return false;
        var column = ColumnAt(current.Column) is { } at && CanEdit(at) ? at : _columns.FirstOrDefault(CanEdit);
        return column is not null && BeginEdit(current.Row, column);
    }

    /// <summary>Opens the row at <paramref name="index"/>'s cell in <paramref name="column"/> for editing.</summary>
    public bool BeginEdit(int index, NexaGridColumn column)
    {
        if (index < 0 || index >= _rows.Count || column.Grid != this || !CanEdit(column)) return false;
        if (_editing is not null && !CommitEdit()) return false;

        var starting = new NexaGridEditStartingEventArgs(CellEditStartingEvent, ItemAt(index), column);
        RaiseEvent(starting);
        if (starting.Cancel) return false;

        // The keyboard goes to the cell first, so the row is kept made, and is in view, wherever the edit takes it.
        if (_selection.Current != new GridCell(index, column.DisplayIndex)) _selection.MoveCurrent(new GridCell(index, column.DisplayIndex));
        ScrollIntoView(index, column);
        UpdateLayout();

        if (RowAt(index)?.CellFor(column) is not { } cell || !cell.OpenEditor()) return false;
        _editing = cell;
        cell.Row?.SetEditing(true);

        if (cell.Editor is { } editor)
        {
            // Everything is selected, so typing replaces it; the page may narrow that as it is told the edit opened.
            if (editor is TextBox box) box.SelectAll();
            editor.LostFocus += OnEditorLostFocus;
            editor.AttachedToVisualTree += FocusEditor;
            if (TopLevel.GetTopLevel(editor) is not null) Dispatcher.UIThread.Post(() => FocusNow(editor), DispatcherPriority.Input);
            RaiseEvent(new NexaGridEditStartedEventArgs(CellEditStartedEvent, cell.DataContext, column, editor));
        }

        _peer?.OnEditingChanged(cell);
        return true;
    }

    private static void FocusEditor(object? sender, global::Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control editor) return;
        editor.AttachedToVisualTree -= FocusEditor;
        Dispatcher.UIThread.Post(() => FocusNow(editor), DispatcherPriority.Input);
    }

    // Focused as a pointer would, not as Tab would: a text box focused by Tab selects everything, undoing a selection the page
    // narrowed as the edit opened — a file name's base without its extension.
    private static void FocusNow(Control editor) => editor.Focus(NavigationMethod.Pointer);

    /// <summary>Ends the open edit with what the editor holds; false where the page refused it and the cell stays open.</summary>
    public bool CommitEdit() => EndEdit(cancel: false, text: null);

    /// <summary>Closes the open edit, writing nothing.</summary>
    public void CancelEdit() => EndEdit(cancel: true, text: null);

    /// <summary>Commits <paramref name="text"/> to the row at <paramref name="index"/>'s cell in <paramref name="column"/>, as UI Automation's Value pattern sets it.</summary>
    internal bool CommitValue(int index, NexaGridColumn column, string? text)
    {
        if (!BeginEdit(index, column)) return false;
        return EndEdit(cancel: false, text: text);
    }

    private bool EndEdit(bool cancel, string? text)
    {
        if (_editing is not { } cell || _ending) return true;
        _ending = true;
        try
        {
            var editor = cell.Editor;
            text ??= editor is null ? null : cell.Column.EditedText(editor);
            var ending = new NexaGridEditEndingEventArgs(CellEditEndingEvent, cell.DataContext, cell.Column, text, cancel);
            RaiseEvent(ending);
            if (!cancel && ending.Cancel)
            {
                if (editor is not null) Dispatcher.UIThread.Post(() => FocusNow(editor), DispatcherPriority.Input);
                return false;
            }

            if (!cancel && !ending.Handled && text is not null) cell.WriteBack(text);

            if (editor is not null)
            {
                editor.LostFocus -= OnEditorLostFocus;
                editor.AttachedToVisualTree -= FocusEditor;
            }
            var hadFocus = editor?.IsKeyboardFocusWithin == true;
            cell.CloseEditor();
            cell.Row?.SetEditing(false);
            _editing = null;
            if (hadFocus) Focus();
            _peer?.OnEditingChanged(cell);
            return true;
        }
        finally
        {
            _ending = false;
        }
    }

    // Leaving the editor commits it, as leaving a cell does in Explorer and a spreadsheet.
    private void OnEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control editor && editor.IsKeyboardFocusWithin) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_editing?.Editor is { } open && ReferenceEquals(open, sender) && !open.IsKeyboardFocusWithin) CommitEdit();
        }, DispatcherPriority.Input);
    }

    private void OnEditingKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CancelEdit();
                e.Handled = true;
                break;
            case Key.Enter when e.KeyModifiers == KeyModifiers.None:
                CommitEdit();
                e.Handled = true;
                break;
            case Key.Tab:
                var back = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                if (CommitEdit()) EditNext(back);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Tab in an edit: the next editable cell along — or back, with Shift — opened in its turn.</summary>
    private void EditNext(bool back)
    {
        var at = _selection.Current;
        while (true)
        {
            var next = GridNavigation.Target(at, back ? GridMove.Previous : GridMove.Next, _rows.Count, _columns.Count, 1, byRow: false);
            if (next == at) return;   // the first or the last cell of the grid: nowhere further to go
            at = next;
            if (ColumnAt(at.Column) is not { } column || !CanEdit(column)) continue;

            _selection.Select(at);
            BeginEdit(at.Row, column);
            return;
        }
    }
}
