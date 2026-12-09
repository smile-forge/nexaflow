using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>
/// Draws a <see cref="ProductViewModel"/>: the Product page. What is here is what only a view knows — the sunburst painted in
/// the theme it is shown in (again when that changes), the menus opened where they were asked for, and the restructure tree's
/// drag and drop. What any of it does is the view-model's. Made once for its page and kept until the page closes, when it lets
/// go of the view-model.
/// </summary>
[ViewFor(typeof(ProductViewModel))]
public partial class ProductView : UserControl, IDisposable
{
    /// <summary>What the restructure tree's drag carries: the node being moved. Never leaves the process.</summary>
    private static readonly DataFormat<RestructureNode> Moving = DataFormat.CreateInProcessFormat<RestructureNode>("Nexaflow.Product.RestructureNode");

    private readonly SunburstPalette _palette;
    private readonly DragArming _arming = new();
    private RestructureNode? _pressed;
    private PointerPressedEventArgs? _press;
    private NexaTreeItem? _dropTarget;
    private ProductViewModel? _model;

    public ProductView()
    {
        InitializeComponent();
        _palette = new SunburstPalette(this);

        Sunburst.ArcClicked      += (_, id) => _model?.OnArcClicked(id);
        Sunburst.CentreClicked   += (_, _)  => _model?.OnCentreClicked();
        Sunburst.ArcRightClicked += (_, e)  => ShowNodeMenu(e.Id);
        ActualThemeVariantChanged += (_, _) => PaintSunburst();

        RestructureTree.AddHandler(PointerPressedEvent, RestructurePressed, RoutingStrategies.Tunnel);
        RestructureTree.AddHandler(PointerMovedEvent, RestructureMoved, RoutingStrategies.Tunnel);
        RestructureTree.AddHandler(PointerReleasedEvent, (_, _) => _arming.Disarm(), RoutingStrategies.Tunnel);
        RestructureTree.AddHandler(ContextRequestedEvent, RestructureMenuAsked);
        DragDrop.SetAllowDrop(RestructureTree, true);
        RestructureTree.AddHandler(DragDrop.DragOverEvent, RestructureDragOver);
        RestructureTree.AddHandler(DragDrop.DragLeaveEvent, (_, _) => MarkDropTarget(null));
        RestructureTree.AddHandler(DragDrop.DropEvent, RestructureDrop);
    }

    public ProductView(ProductViewModel model) : this() => DataContext = model;

    private ProductViewModel Model => _model ?? throw new InvalidOperationException("The Product page is drawn only for a product.");

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as ProductViewModel;
        if (_model is not null) _model.PropertyChanged += OnModelChanged;
        PaintSunburst();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProductViewModel.SunburstRoot)) PaintSunburst();
    }

    private void PaintSunburst() => Sunburst.Root = _palette.Paint(_model?.SunburstRoot);

    // ── Menus — each built before it is shown (a menu filled as it opens shows empty) ──

    /// <summary>⋮: the version's actions.</summary>
    private void VersionMenu_Click(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        menu.Items.Add(Item("ProductManager.Menu.TakeSnapshot", Model.ShowTakeSnapshotCommand));
        menu.Items.Add(Item("ProductManager.Menu.DeleteSnapshot", Model.DeleteSnapshotCommand));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("ProductManager.Menu.Restructure", Model.ShowRestructureCommand, enabled: Model.IsEditable));
        menu.Items.Add(Item("ProductManager.Menu.ValidateSnaplinks", Model.OpenIntegrityCommand));
        menu.Items.Add(Item("ProductManager.Menu.OpenGraph", Model.OpenGraphCommand));
        menu.Items.Add(Item("ProductManager.Menu.RegenerateGraph", Model.GenerateGraphCommand));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("ProductManager.Menu.Settings", Model.ShowSettingsCommand));
        Show(menu, VersionMenuButton, atPointer: false);
    }

    /// <summary>A right-click on an arc: the node's edits, or on the centre at the root, a new top-level node.</summary>
    private void ShowNodeMenu(string id)
    {
        if (!Model.IsEditable) return;   // snapshots are read-only

        var menu = new MenuFlyout();
        if (id == ProductViewModel.ProductRootSentinel)
        {
            menu.Items.Add(Item("ProductManager.Menu.AddRootNode", Model.AddChildCommand, parameter: null));
            Show(menu, Sunburst, atPointer: true);
            return;
        }

        menu.Items.Add(Item("ProductManager.Menu.AddChildNode", Model.AddChildCommand, parameter: id));
        menu.Items.Add(Item("ProductManager.Menu.Rename", Model.RenameNodeCommand, parameter: id));
        menu.Items.Add(Item("ProductManager.Menu.Delete", Model.DeleteNodeCommand, parameter: id));
        menu.Items.Add(new Separator());
        menu.Items.Add(Action("ProductManager.Menu.Promote", () => Model.PromoteNode(id), Model.CanPromoteNode(id)));
        menu.Items.Add(Action("ProductManager.Menu.Demote", () => Model.DemoteNode(id), Model.CanDemoteNode(id)));
        menu.Items.Add(Action("ProductManager.Menu.InsertParent", () => Model.InsertParentAbove(id)));
        menu.Items.Add(new Separator());
        foreach (var status in StatusInfo.All)
            menu.Items.Add(new MenuItem
            {
                Header  = Str.Format("ProductManager.Menu.StatusFormat", StatusInfo.Display(status)),
                Command = new RelayCommand(() => Model.SetNodeStatus(id, status)),
            });
        Show(menu, Sunburst, atPointer: true);
    }

    /// <summary>"+ concern": the product's concerns this node does not carry yet.</summary>
    private void AddConcern_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor || Model.AddableConcerns.Count == 0) return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var name in Model.AddableConcerns)
            menu.Items.Add(new MenuItem { Header = name, Command = Model.AddConcernCommand, CommandParameter = name });
        Show(menu, anchor, atPointer: false);
    }

    /// <summary>A concern's 🔗: its snaplinks (each opens in a new tab), then "Modify…".</summary>
    private void ConcernAttach_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: ConcernBox box } anchor) return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var link in box.Snaplinks)
        {
            menu.Items.Add(new MenuItem { Header = SnaplinkRow.FileLabelOf(link), Command = new RelayCommand(() => Model.OpenSnaplink(link)) });
        }
        if (box.Snaplinks.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("ProductManager.Menu.ModifySnaplinks", box.EditSnaplinksCommand));
        Show(menu, anchor, atPointer: false);
    }

    /// <summary>The node's own 🔗: its snaplinks, then "Modify…" — the same as a concern's.</summary>
    private void NodeAttach_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control anchor) return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var row in Model.Snaplinks)
            menu.Items.Add(new MenuItem { Header = row.FileLabel, Command = row.OpenCommand });
        if (Model.Snaplinks.Count > 0) menu.Items.Add(new Separator());
        menu.Items.Add(Item("ProductManager.Menu.ModifySnaplinks", Model.EditNodeSnaplinksCommand));
        Show(menu, anchor, atPointer: false);
    }

    private static MenuItem Item(string key, ICommand command, object? parameter = null, bool enabled = true) =>
        new() { Header = Str.Get(key), Command = command, CommandParameter = parameter, IsEnabled = enabled };

    private static MenuItem Action(string key, Action run, bool enabled = true) =>
        new() { Header = Str.Get(key), Command = new RelayCommand(run), IsEnabled = enabled };

    private static void Show(MenuFlyout menu, Control anchor, bool atPointer)
    {
        FlyoutBase.SetAttachedFlyout(anchor, menu);
        menu.ShowAt(anchor, atPointer);
    }

    // ── The restructure tree: a node dragged onto another moves under it; onto empty space, to the top ──

    private void RestructurePressed(object? sender, PointerPressedEventArgs e)
    {
        _arming.Disarm();
        if (!e.GetCurrentPoint(RestructureTree).Properties.IsLeftButtonPressed) return;
        _pressed = NodeUnder(e.Source);
        if (_pressed is null || _pressed.IsProductRoot) return;   // the product row is where nodes go, not one that moves
        _press = e;
        _arming.Arm(e.GetPosition(RestructureTree));
    }

    private async void RestructureMoved(object? sender, PointerEventArgs e)
    {
        _arming.ObserveButton(e.GetCurrentPoint(RestructureTree).Properties.IsLeftButtonPressed);
        if (!_arming.ShouldStart(e.GetPosition(RestructureTree)) || _pressed is not { } dragged || _press is not { } press) return;

        using var data = new DataTransfer();
        data.Add(DataTransferItem.Create(Moving, dragged));
        await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
        MarkDropTarget(null);
    }

    private void RestructureDragOver(object? sender, DragEventArgs e)
    {
        var ours = e.DataTransfer.Contains(Moving);
        e.DragEffects = ours ? DragDropEffects.Move : DragDropEffects.None;
        MarkDropTarget(ours ? ItemUnder(e.Source) : null);
        e.Handled = true;
    }

    private void RestructureDrop(object? sender, DragEventArgs e)
    {
        MarkDropTarget(null);
        if (e.DataTransfer.TryGetValue(Moving) is not { } dragged) return;
        // Onto a node: under it. Onto empty space: top level.
        Model.ReparentNode(dragged.Id, NodeUnder(e.Source)?.Id);
        e.Handled = true;
    }

    /// <summary>A right-click on a node of the restructure tree: delete it.</summary>
    private void RestructureMenuAsked(object? sender, ContextRequestedEventArgs e)
    {
        if (NodeUnder(e.Source) is not { IsProductRoot: false } node || ItemUnder(e.Source) is not { } item) return;
        var menu = new MenuFlyout();
        menu.Items.Add(Item("ProductManager.Menu.Delete", Model.DeleteNodeCommand, parameter: node.Id));
        Show(menu, item, atPointer: true);
        e.Handled = true;
    }

    private void MarkDropTarget(NexaTreeItem? item)
    {
        if (ReferenceEquals(item, _dropTarget)) return;
        _dropTarget?.Classes.Remove("dropTarget");
        _dropTarget = item;
        _dropTarget?.Classes.Add("dropTarget");
    }

    private NexaTreeItem? ItemUnder(object? source) =>
        (source as Visual)?.FindAncestorOfType<NexaTreeItem>(includeSelf: true);

    private RestructureNode? NodeUnder(object? source) => ItemUnder(source)?.DataContext as RestructureNode;

    /// <summary>The page closed: the view-model lets go of its watches and its share of the product.</summary>
    public void Dispose()
    {
        if (_model is null) return;
        _model.PropertyChanged -= OnModelChanged;
        _model.Dispose();
        _model = null;
    }
}
