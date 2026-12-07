using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The layers panel, bound to a <see cref="LayersViewModel"/>: a click on a row's thumbnail makes its layer active, one on
/// its mask's makes the mask active — Alt shows the mask alone, Ctrl loads it as the selection, Shift turns it off — and a row
/// dragged onto another moves its layer above it, below it, or into it where it is a group. The drag never leaves the panel: it
/// carries the layer in a format of this process's own, so nothing outside takes it.
/// </summary>
public partial class LayersPanel : UserControl
{
    /// <summary>How far a press wanders, in DIPs, before it is a drag rather than a click.</summary>
    private const double DragThreshold = 4;

    private static readonly DataFormat<LayerDrag> DragFormat = DataFormat.CreateInProcessFormat<LayerDrag>("Nexaflow.Images.Layer");

    /// <summary>What a row's drag carries: the layer it moves.</summary>
    private sealed record LayerDrag(Guid Layer);

    private PointerPressedEventArgs? _press;
    private Point _pressedAt;
    private LayerItem? _pressed;

    public LayersPanel()
    {
        InitializeComponent();
        LayerList.AddHandler(PointerPressedEvent, ListPressed, RoutingStrategies.Tunnel);
        LayerList.AddHandler(PointerMovedEvent, ListMoved, RoutingStrategies.Tunnel);
        LayerList.AddHandler(PointerReleasedEvent, (_, _) => Forget(), RoutingStrategies.Tunnel);
        LayerList.AddHandler(DragDrop.DragOverEvent, ListDragOver);
        LayerList.AddHandler(DragDrop.DropEvent, ListDropped);
        LayerList.AddHandler(Button.ClickEvent, ThumbnailClicked);
        CanvasGroup.Opened += (_, _) => Layers?.BeginCanvasSizeCommand.Execute(null);
    }

    private LayersViewModel? Layers => DataContext as LayersViewModel;

    // ── A row's thumbnails ──────────────────────────────────────────────────

    private void ThumbnailClicked(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { DataContext: LayerItem item } button || Layers is not { } layers) return;
        if (button.Classes.Contains("thumbnail")) layers.ActivateCommand.Execute(item);
        else if (button.Classes.Contains("mask"))
        {
            var held = Keys(button);
            if ((held & KeyModifiers.Alt) != 0) layers.ShowMaskAloneCommand.Execute(item);
            else if ((held & KeyModifiers.Control) != 0) layers.LoadMaskAsSelectionCommand.Execute(item);
            else if ((held & KeyModifiers.Shift) != 0) layers.ToggleMaskEnabledCommand.Execute(item);
            else layers.ActivateMaskCommand.Execute(item);
        }
        else return;
        e.Handled = true;
    }

    /// <summary>The keys held as the press that clicked <paramref name="button"/> came down.</summary>
    private KeyModifiers Keys(Button button) =>
        _press is { } press && ReferenceEquals(ItemAt(press.Source), button.DataContext) ? press.KeyModifiers : KeyModifiers.None;

    // ── Dragging a row onto another ─────────────────────────────────────────

    private void ListPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(LayerList).Properties.IsLeftButtonPressed) return;
        _press = e;
        _pressedAt = e.GetPosition(LayerList);
        _pressed = ItemAt(e.Source);
        // A press on the row itself, not on a control in it, makes its layer active.
        if (_pressed is not null && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is null
                                 && (e.Source as Visual)?.FindAncestorOfType<CheckBox>(includeSelf: true) is null)
            Layers?.ActivateCommand.Execute(_pressed);
    }

    private async void ListMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } dragged || _press is not { } press || !e.GetCurrentPoint(LayerList).Properties.IsLeftButtonPressed) return;
        var moved = e.GetPosition(LayerList) - _pressedAt;
        if (Math.Abs(moved.X) < DragThreshold && Math.Abs(moved.Y) < DragThreshold) return;
        Forget();

        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DragFormat, new LayerDrag(dragged.Id)));
        await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
    }

    private void Forget()
    {
        _pressed = null;
    }

    private void ListDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DragFormat) && RowAt(e.Source) is not null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void ListDropped(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(DragFormat) is not { } dragged || Layers is not { } layers) return;
        e.Handled = true;
        if (RowAt(e.Source) is not { DataContext: LayerItem target } row) return;
        double y = e.GetPosition(row).Y / Math.Max(1, row.Bounds.Height);
        var drop = target.Kind == LayerKind.Group && y is > 0.3 and < 0.7 ? LayerDrop.Into : y < 0.5 ? LayerDrop.Above : LayerDrop.Below;
        layers.Move(dragged.Layer, target.Id, drop);
    }

    private static LayerItem? ItemAt(object? source) => RowAt(source)?.DataContext as LayerItem;

    private static ListBoxItem? RowAt(object? source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
}
