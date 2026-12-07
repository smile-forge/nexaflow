using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Json.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Json.Views;

/// <summary>
/// Draws a <see cref="JsonViewModel"/>: the JSON page. What it holds here is only what the controls alone can say — which rows are in
/// view, so a windowed file reads the batches near them; which row a drag is over, and which half, so a node lands beside its sibling;
/// the keys a tree takes (Right and Left to open and close, Alt+Up and Alt+Down to move); when a node's editor lets go of the keyboard,
/// so what was written is taken in; and bringing a row into sight when the page asks.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes: the file is read the first time it is shown,
/// and the view-model let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(JsonViewModel))]
public partial class JsonView : UserControl, IDisposable
{
    /// <summary>How far, in pixels, a pressed row must be pulled before it is being dragged rather than clicked.</summary>
    private const double DragThreshold = 5.0;

    private JsonViewModel? _model;
    private bool _read;

    // A row pressed, where, and — once pulled past the threshold — the sibling it would land beside.
    private JsonTreeDisplayItem? _pressed;
    private Point _pressedAt;
    private bool _dragging;
    private (JsonTreeDisplayItem Target, bool Before)? _drop;

    // Whether the keyboard was on a row the list has just let go of.
    private bool _keyboardLeftWithRow;

    public JsonView() => InitializeComponent();

    internal JsonView(JsonViewModel model) : this()
    {
        _model = model;

        // Copying and pasting in a node's text, as IO.Documents writes a copy and reads a paste.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));

        DataContext = model;
        model.ScrollToItemRequested += OnScrollToItem;

        // Where the view is, wherever the scrolling came from — the wheel, the bar, a row brought into sight.
        DisplayList.AddHandler(ScrollViewer.ScrollChangedEvent, OnListScrolled, handledEventsToo: true);
        RootTable.AddHandler(ScrollViewer.ScrollChangedEvent, OnTableScrolled, handledEventsToo: true);

        // A row dragged among its siblings. Tunnelled, so a press is seen before the list selects with it.
        DisplayList.AddHandler(PointerPressedEvent, OnRowPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        DisplayList.AddHandler(PointerMovedEvent, OnRowDragged, RoutingStrategies.Tunnel, handledEventsToo: true);
        DisplayList.AddHandler(PointerReleasedEvent, OnRowDropped, RoutingStrategies.Tunnel, handledEventsToo: true);
        DisplayList.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), handledEventsToo: true);

        // The keyboard stays in the list when the row it was on is replaced — a placeholder by the item it stood for.
        DisplayList.ContainerClearing += (_, e) => _keyboardLeftWithRow |= e.Container.IsKeyboardFocusWithin;
        DisplayList.SelectionChanged += OnListSelectionChanged;

        // The tree's keys, ahead of the list's own: Alt+Up would otherwise only move the selection.
        DisplayList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Shown: the file is read the first time, and not again on coming back to the page.</summary>
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is null || _read) return;

        _read = true;
        await _model.LoadAsync(CancellationToken.None);
    }

    /// <summary>The page closed: the view-model stops its reads and lets go of the table.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        _model.ScrollToItemRequested -= OnScrollToItem;
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    // ── Bringing a row into sight ─────────────────────────────────────────────

    /// <summary>
    /// After the list has made the row: scrolled to it in whichever of the list or the table shows it, and — where the keyboard was in the
    /// list — given the keyboard, so a row moved or a node opened from the keys keeps it.
    /// </summary>
    private void OnScrollToItem(object? sender, JsonDisplayItem item) => Dispatcher.UIThread.Post(() =>
    {
        if (_model is null) return;

        if (_model.IsRootTableShown && item is JsonTableRowDisplayItem row)
        {
            RootTable.SelectedItem = row;
            RootTable.ScrollIntoView(row);
            return;
        }

        DisplayList.ScrollIntoView(item);
        if (DisplayList.IsKeyboardFocusWithin && DisplayList.ContainerFromItem(item) is { } container)
            container.Focus(NavigationMethod.Directional);
    }, DispatcherPriority.Loaded);

    // ── The rows in view ──────────────────────────────────────────────────────

    /// <summary>The list scrolled: the rows it holds now, by index, are where the view is — and any placeholder near them is read in.</summary>
    private void OnListScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (_model is not { HasVirtualItems: true }) return;

        var first = int.MaxValue;
        var last  = -1;
        foreach (var container in DisplayList.GetRealizedContainers())
        {
            var index = DisplayList.IndexFromContainer(container);
            if (index < 0) continue;
            first = Math.Min(first, index);
            last  = Math.Max(last, index);
        }
        if (last < 0) return;

        _model.SetVisibleRange(first, last);
        _model.TriggerVirtualLoads();
    }

    /// <summary>The table scrolled: the rows it holds now are where the view is, in the table's own numbering.</summary>
    private void OnTableScrolled(object? sender, ScrollChangedEventArgs e)
    {
        if (_model is not { HasVirtualItems: true }) return;

        var first = int.MaxValue;
        var last  = -1;
        foreach (var row in RootTable.RealizedRows)
        {
            if (row.Index < 0) continue;
            first = Math.Min(first, row.Index);
            last  = Math.Max(last, row.Index);
        }
        if (last >= 0) _model.ShowTableRows(first, last);
    }

    /// <summary>A row picked in the table is the page's selection, as a row picked in the list is.</summary>
    private void OnTableSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_model is not null && RootTable.SelectedItem is JsonDisplayItem row && !ReferenceEquals(row, _model.SelectedDisplayItem))
            _model.SelectedDisplayItem = row;
    }

    /// <summary>
    /// A row picked once the one the keyboard was on has gone: the keyboard goes to it, once the list has made it, so the keys go on
    /// working where they were — Home after End, for one.
    /// </summary>
    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_keyboardLeftWithRow || DisplayList.SelectedItem is not { } picked) return;

        _keyboardLeftWithRow = false;
        Dispatcher.UIThread.Post(() => DisplayList.ContainerFromItem(picked)?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
    }

    // ── A node's editor ───────────────────────────────────────────────────────

    /// <summary>
    /// The editor let go of the keyboard: what was written is taken into the document, where it differs from what was last taken in.
    /// The row is read from the editor now — the list may have handed the editor another row since it was made.
    /// </summary>
    private void OnInlineEditorLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_model is null || sender is not Control { DataContext: JsonInlineTextDisplayItem item }) return;
        if (!item.Document.IsDirty) return;

        _model.CommitRawJson(item.Node, item.Document.ToString());
        item.Document.MarkSaved();
    }

    // ── Keys ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Right opens the selected row, or goes into it; Left closes it, or goes out to its parent; Alt+Up and Alt+Down move it among its
    /// siblings. Not while the keys are a node's editor's or its table's.
    /// </summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null || IsInsideContent(e.Source)) return;

        var command = (e.Key, e.KeyModifiers) switch
        {
            (Key.Right, KeyModifiers.None) => _model.ExpandSelectedCommand,
            (Key.Left,  KeyModifiers.None) => _model.CollapseSelectedCommand,
            (Key.Up,    KeyModifiers.Alt)  => _model.MoveSelectedUpCommand,
            (Key.Down,  KeyModifiers.Alt)  => _model.MoveSelectedDownCommand,
            _                              => null,
        };
        if (command is null || !command.CanExecute(null)) return;

        command.Execute(null);
        e.Handled = true;
    }

    /// <summary>Whether <paramref name="source"/> is inside a node's editor or table, which take the keys and the pointer themselves.</summary>
    private static bool IsInsideContent(object? source)
        => source is Visual visual
        && (visual.FindAncestorOfType<NexaTextSurface>(includeSelf: true) is not null
            || visual.FindAncestorOfType<NexaGrid>(includeSelf: true) is not null);

    // ── Dragging a row among its siblings ─────────────────────────────────────

    private void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        if (!e.GetCurrentPoint(DisplayList).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) is not null) return;   // the expander
        if (IsInsideContent(e.Source)) return;

        _pressed   = RowUnder(e.Source) as JsonTreeDisplayItem;
        _pressedAt = e.GetPosition(DisplayList);
    }

    private void OnRowDragged(object? sender, PointerEventArgs e)
    {
        if (_pressed is null) return;
        if (!e.GetCurrentPoint(DisplayList).Properties.IsLeftButtonPressed) { EndDrag(); return; }

        var at = e.GetPosition(DisplayList);
        if (!_dragging)
        {
            if (Math.Abs(at.X - _pressedAt.X) < DragThreshold && Math.Abs(at.Y - _pressedAt.Y) < DragThreshold) return;
            if (_pressed.Node.Parent is null) { _pressed = null; return; }   // the root has no siblings to move among

            _dragging = true;
            e.Pointer.Capture(DisplayList);
        }

        ShowDrop(at);
        e.Handled = true;
    }

    private void OnRowDropped(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging && _pressed is { } moved && _drop is { } drop)
        {
            e.Handled = true;
            var model = _model;
            EndDrag();
            e.Pointer.Capture(null);
            model?.MoveNode(moved.Node, drop.Target.Node, drop.Before);
            return;
        }
        if (_dragging) e.Pointer.Capture(null);
        EndDrag();
    }

    /// <summary>The sibling under <paramref name="at"/>, and which half — a line at its top or bottom edge — or nothing where a drop is refused.</summary>
    private void ShowDrop(Point at)
    {
        _drop = null;
        DropLine.IsVisible = false;

        if (_pressed is null || DisplayList.InputHitTest(at) is not Visual hit) return;
        if (hit.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: JsonTreeDisplayItem target } container) return;
        if (ReferenceEquals(target, _pressed) || target.Node.Parent is null || target.Node.Parent != _pressed.Node.Parent) return;

        if (container.TranslatePoint(default, DropLayer) is not { } top) return;
        var height = container.Bounds.Height;
        var before = at.Y < (container.TranslatePoint(new Point(0, height / 2), DisplayList)?.Y ?? 0);
        var indent = target.Depth * 16 + 18;

        Canvas.SetLeft(DropLine, top.X + indent);
        Canvas.SetTop(DropLine, before ? top.Y - 1 : top.Y + height - 1);
        DropLine.Width     = Math.Max(0, container.Bounds.Width - indent);
        DropLine.IsVisible = true;
        _drop = (target, before);
    }

    private void EndDrag()
    {
        _pressed  = null;
        _dragging = false;
        _drop     = null;
        DropLine.IsVisible = false;
    }

    private static JsonDisplayItem? RowUnder(object? source)
        => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as JsonDisplayItem;
}
