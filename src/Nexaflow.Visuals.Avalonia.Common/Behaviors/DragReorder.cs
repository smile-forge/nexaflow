using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>Asks the owner of a list to move <see cref="Items"/> so they land at <see cref="ToIndex"/>, a gap counted
/// in the list as it stands before the move (0 before the first item, <c>Count</c> after the last).</summary>
/// <param name="Item">The item the pointer carried.</param>
/// <param name="ToIndex">The gap the drop landed in.</param>
public sealed record ReorderRequest(object Item, int ToIndex)
{
    /// <summary>Everything dragged, in list order: the selection when the list moves it, otherwise just
    /// <see cref="Item"/>.</summary>
    public IReadOnlyList<object> Items { get; init; } = [Item];
}

/// <summary>
/// Drag-to-reorder for any <see cref="ItemsControl"/>: set <c>DragReorder.Command</c> and dragging an item past the
/// platform's drag threshold, then dropping it in the list, executes the command with a <see cref="ReorderRequest"/>. The
/// view-model does the move, so the list's order stays its to decide. The drop lands in the gap nearest the pointer
/// (<see cref="ItemGaps"/>), margins and the space after the last item included.
/// <para>
/// Opt-in, each its own attached property: <c>ShowsInsertion</c> draws an <see cref="InsertionMarker"/> in that gap
/// while the drag is over the list; <c>AutoScrolls</c> scrolls the list's own <see cref="ScrollViewer"/> while the
/// pointer is near one of its edges; <c>MovesSelection</c> drags the whole selection, in list order, when the grabbed
/// item is part of it.
/// </para>
/// </summary>
public static class DragReorder
{
    /// <summary>What a drag carries: the grabbed item and everything moving with it. Never leaves the process.</summary>
    private sealed record Payload(object Item, IReadOnlyList<object> Items);

    private static readonly DataFormat<Payload> Format = DataFormat.CreateInProcessFormat<Payload>("Nexaflow.DragReorder.Item");

    /// <summary>How near an edge of the list's viewport, in DIPs, the pointer has to be to scroll it.</summary>
    private const double AutoScrollEdge = 24;

    /// <summary>The fewest milliseconds between two scroll steps, so the speed does not follow how often
    /// <c>DragOver</c> fires.</summary>
    private const long AutoScrollInterval = 50;

    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, ICommand?>("Command", typeof(DragReorder));

    public static ICommand? GetCommand(AvaloniaObject d) => d.GetValue(CommandProperty);
    public static void SetCommand(AvaloniaObject d, ICommand? value) => d.SetValue(CommandProperty, value);

    /// <summary>Draws the gap a drop would land in while a drag is over the list.</summary>
    public static readonly AttachedProperty<bool> ShowsInsertionProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("ShowsInsertion", typeof(DragReorder));

    public static bool GetShowsInsertion(AvaloniaObject d) => d.GetValue(ShowsInsertionProperty);
    public static void SetShowsInsertion(AvaloniaObject d, bool value) => d.SetValue(ShowsInsertionProperty, value);

    /// <summary>Scrolls the list while a drag holds the pointer near an edge of its viewport, so a drop can reach
    /// items that are off screen.</summary>
    public static readonly AttachedProperty<bool> AutoScrollsProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("AutoScrolls", typeof(DragReorder));

    public static bool GetAutoScrolls(AvaloniaObject d) => d.GetValue(AutoScrollsProperty);
    public static void SetAutoScrolls(AvaloniaObject d, bool value) => d.SetValue(AutoScrollsProperty, value);

    /// <summary>
    /// Drags every selected item, in list order, when the grabbed one is selected. In a multiple-selection
    /// <see cref="ListBox"/> a plain press on a selected item leaves the selection alone until the button comes up, so
    /// a drag can carry it; released without a drag, it is the ordinary click and selects just that item.
    /// </summary>
    public static readonly AttachedProperty<bool> MovesSelectionProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, bool>("MovesSelection", typeof(DragReorder));

    public static bool GetMovesSelection(AvaloniaObject d) => d.GetValue(MovesSelectionProperty);
    public static void SetMovesSelection(AvaloniaObject d, bool value) => d.SetValue(MovesSelectionProperty, value);

    private static readonly AttachedProperty<Press?> PressProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, Press?>("Press", typeof(DragReorder));

    private static readonly AttachedProperty<InsertionMarker?> MarkerProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, InsertionMarker?>("Marker", typeof(DragReorder));

    private static readonly AttachedProperty<long> LastScrollProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, long>("LastScroll", typeof(DragReorder));

    /// <summary>A press on an item that may become a drag — the press itself, which a drag is started from.
    /// <paramref name="OwesClick"/>: the list's own handling of it was held back, and is due if the button comes up
    /// without one.</summary>
    private sealed record Press(PointerPressedEventArgs Pressed, Point Origin, Control Container, bool OwesClick);

    private static readonly EventHandler<PointerPressedEventArgs> Pressed = OnPressed;
    private static readonly EventHandler<PointerReleasedEventArgs> Released = OnReleased;
    private static readonly EventHandler<PointerEventArgs> Moved = OnMoved;
    private static readonly EventHandler<DragEventArgs> Hovered = OnDragOver;
    private static readonly EventHandler<DragEventArgs> Left = OnDragLeave;
    private static readonly EventHandler<DragEventArgs> Dropped = OnDrop;

    /// <summary>A press the list held back is being handed to its item: not one to start a drag from.</summary>
    private static bool _replaying;

    static DragReorder() => CommandProperty.Changed.AddClassHandler<ItemsControl>(OnCommandChanged);

    /// <summary>A drag of <paramref name="item"/>, and <paramref name="items"/> with it, as a list here starts one.</summary>
    internal static DataTransfer Carrying(object item, IReadOnlyList<object> items)
    {
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(Format, new Payload(item, items)));
        return data;
    }

    private static void OnCommandChanged(ItemsControl list, AvaloniaPropertyChangedEventArgs e)
    {
        list.RemoveHandler(InputElement.PointerPressedEvent, Pressed);
        list.RemoveHandler(InputElement.PointerReleasedEvent, Released);
        list.RemoveHandler(InputElement.PointerMovedEvent, Moved);
        list.RemoveHandler(DragDrop.DragEnterEvent, Hovered);
        list.RemoveHandler(DragDrop.DragOverEvent, Hovered);
        list.RemoveHandler(DragDrop.DragLeaveEvent, Left);
        list.RemoveHandler(DragDrop.DropEvent, Dropped);
        if (e.NewValue is null) return;

        DragDrop.SetAllowDrop(list, true);   // its own: a reorder is the list's to take, not the window's
        list.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, Released, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, Moved, RoutingStrategies.Tunnel);
        list.AddHandler(DragDrop.DragEnterEvent, Hovered);
        list.AddHandler(DragDrop.DragOverEvent, Hovered);
        list.AddHandler(DragDrop.DragLeaveEvent, Left);
        list.AddHandler(DragDrop.DropEvent, Dropped);
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_replaying || sender is not ItemsControl list) return;
        list.ClearValue(PressProperty);

        var point = e.GetCurrentPoint(list);
        if (!point.Properties.IsLeftButtonPressed || ContainerAt(list, e.Source) is not { } container) return;

        // A plain press on an item of a multiple selection would collapse the selection to that item before a drag
        // could carry the rest, so the list does not see it yet.
        var owesClick = GetMovesSelection(list)
                     && list is ListBox { SelectionMode: var mode }
                     && mode.HasFlag(SelectionMode.Multiple) && !mode.HasFlag(SelectionMode.Toggle)
                     && container is ListBoxItem { IsSelected: true }
                     && e.KeyModifiers == KeyModifiers.None;
        list.SetValue(PressProperty, new Press(e, point.Position, container, owesClick));
        if (owesClick) e.Handled = true;
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is not ItemsControl list || list.GetValue(PressProperty) is not { } press) return;

        list.ClearValue(PressProperty);
        if (press.OwesClick) ReplayPress(list, press, e);
    }

    /// <summary>
    /// Hands the item the press its list held back, through the item's own handling, so the selection, the anchor a
    /// later Shift+click extends from and the focus all come out as an undeferred click leaves them.
    /// </summary>
    private static void ReplayPress(ItemsControl list, Press press, PointerReleasedEventArgs up)
    {
        if (TopLevel.GetTopLevel(list) is not { } root) return;

        _replaying = true;
        try
        {
            press.Container.RaiseEvent(new PointerPressedEventArgs(
                press.Container, up.Pointer, root, up.GetPosition(root), up.Timestamp,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                KeyModifiers.None));
        }
        finally
        {
            _replaying = false;
        }
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not ItemsControl list || list.GetValue(PressProperty) is not { } press) return;

        var current = e.GetCurrentPoint(list);
        if (!current.Properties.IsLeftButtonPressed || Application.Current?.PlatformSettings is not { } platform) return;

        // The platform's drag threshold: how far a press may wander and still be a click.
        var threshold = platform.GetTapSize(e.Pointer.Type);
        var delta = current.Position - press.Origin;
        if (Math.Abs(delta.X) < threshold.Width && Math.Abs(delta.Y) < threshold.Height) return;

        list.ClearValue(PressProperty);
        if (list.IndexFromContainer(press.Container) < 0 || list.ItemFromContainer(press.Container) is not { } item) return;

        StartDrag(press.Pressed, Carrying(item, GetMovesSelection(list) ? DraggedItems(list, item) : [item]));
    }

    /// <summary>The drag, for as long as it runs; what fails in it goes to the dispatcher's own reporting.</summary>
    private static async void StartDrag(PointerPressedEventArgs pressed, DataTransfer data)
    {
        using IDisposable carried = data;
        await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Move);
    }

    /// <summary>The selected items in list order when <paramref name="grabbed"/> is one of them; otherwise just
    /// it.</summary>
    private static IReadOnlyList<object> DraggedItems(ItemsControl list, object grabbed)
    {
        var selected = list switch
        {
            ListBox l  => l.SelectedItems,
            TreeView t => t.SelectedItems,
            _          => null,
        };
        if (selected is null || selected.Count < 2 || !selected.Contains(grabbed)) return [grabbed];

        var chosen  = new HashSet<object>(selected.Cast<object>());
        var ordered = new List<object>(chosen.Count);
        foreach (var item in list.Items)
            if (item is not null && chosen.Contains(item)) ordered.Add(item);
        return ordered;
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not ItemsControl list) return;
        var ours = e.DataTransfer.Contains(Format);
        e.DragEffects = ours ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        if (!ours) return;

        if (GetAutoScrolls(list)) AutoScroll(list, e);
        if (GetShowsInsertion(list)) MarkerOf(list).Show(list, DropIndex(list, e));
    }

    private static void OnDragLeave(object? sender, DragEventArgs e) =>
        (sender as ItemsControl)?.GetValue(MarkerProperty)?.Clear();

    private static void OnDrop(object? sender, DragEventArgs e)
    {
        if (sender is not ItemsControl list) return;
        list.GetValue(MarkerProperty)?.Clear();
        if (e.DataTransfer.TryGetValue(Format) is not { } payload || GetCommand(list) is not { } command) return;

        var request = new ReorderRequest(payload.Item, DropIndex(list, e)) { Items = payload.Items };
        if (command.CanExecute(request)) command.Execute(request);
        e.Handled = true;
    }

    private static int DropIndex(ItemsControl list, DragEventArgs e) => ItemGaps.GapAt(list, e.GetPosition(list));

    /// <summary>The marker <paramref name="list"/> draws its gap with, made the first time it is wanted.</summary>
    internal static InsertionMarker MarkerOf(ItemsControl list)
    {
        if (list.GetValue(MarkerProperty) is { } marker) return marker;
        marker = new InsertionMarker();
        list.SetValue(MarkerProperty, marker);
        return marker;
    }

    /// <summary>One line's step toward the edge the pointer is near, at most every <see cref="AutoScrollInterval"/>.</summary>
    private static void AutoScroll(ItemsControl list, DragEventArgs e)
    {
        if (FindScrollViewer(list, list) is not { } viewer) return;

        var now = Environment.TickCount64;
        if (now - list.GetValue(LastScrollProperty) < AutoScrollInterval) return;

        var p = e.GetPosition(viewer);
        var (offset, most, size) = (viewer.Offset, viewer.ScrollBarMaximum, viewer.Bounds.Size);
        var scrolled = false;
        if (most.Y > 0)
        {
            if (p.Y < AutoScrollEdge && offset.Y > 0) { viewer.LineUp(); scrolled = true; }
            else if (p.Y > size.Height - AutoScrollEdge && offset.Y < most.Y) { viewer.LineDown(); scrolled = true; }
        }
        if (most.X > 0)
        {
            if (p.X < AutoScrollEdge && offset.X > 0) { viewer.LineLeft(); scrolled = true; }
            else if (p.X > size.Width - AutoScrollEdge && offset.X < most.X) { viewer.LineRight(); scrolled = true; }
        }
        if (scrolled) list.SetValue(LastScrollProperty, now);
    }

    /// <summary>The list's own scroll viewer — its template's, never one inside an item.</summary>
    private static ScrollViewer? FindScrollViewer(ItemsControl list, Visual root)
    {
        foreach (var child in root.GetVisualChildren())
        {
            if (child is ScrollViewer viewer) return viewer;
            if (ReferenceEquals(child, list.ItemsPanelRoot)) continue;
            if (FindScrollViewer(list, child) is { } found) return found;
        }
        return null;
    }

    /// <summary>The item container the event came from — its own, not a nested list's.</summary>
    private static Control? ContainerAt(ItemsControl list, object? source)
    {
        for (var node = source as Visual; node is not null && !ReferenceEquals(node, list); node = node.GetVisualParent())
            if (node is Control control && list.IndexFromContainer(control) >= 0) return control;
        return null;
    }
}
