using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.Views;

/// <summary>
/// Draws a <see cref="UsbProbeViewModel"/>: the USB page. What it holds here is only what bindings cannot say — which columns
/// the listing has for the place open, which place a right-click is over (the menu acts on that place, not on the one open),
/// and that a row opened by a double-click or Enter is opened.
/// <para>
/// Made once for its page and kept until the page closes, when the view-model — and the inventory it shares — is let go. The
/// machine is read the first time the page is shown, not when the tab is merely defined.
/// </para>
/// </summary>
[ViewFor(typeof(UsbProbeViewModel))]
public partial class UsbProbeView : UserControl, IDisposable
{
    readonly UsbProbeViewModel? _model;
    readonly NexaGridColumn[] _topologyColumns = [], _structureColumns = [];

    public UsbProbeView() => InitializeComponent();

    public UsbProbeView(UsbProbeViewModel model) : this()
    {
        _model = model;
        DataContext = model;
        _topologyColumns = [NameColumn, PortColumn, IdsColumn, SpeedColumn, DriverColumn, PowerColumn, SummaryColumn];
        _structureColumns = [NameColumn, TypeColumn, SummaryColumn, OffsetColumn, LengthColumn];
        ShowColumns();
        model.PropertyChanged += OnModelChanged;
        // Heard even where the grid has handled the press itself, so a press on no row always lands here.
        Listing.AddHandler(PointerPressedEvent, OnListingPressed, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>A left press on the listing's blank space — below the last row, not a header or a scroll bar — clears the
    /// selection, so the detail pane shows the place open.</summary>
    void OnListingPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_model is null || !e.GetCurrentPoint(Listing).Properties.IsLeftButtonPressed) return;
        if (e.Source is not Visual source || Listing.RowUnder(source) is not null) return;
        if (source.FindAncestorOfType<NexaGridColumnHeader>(includeSelf: true) is not null
            || source.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) is not null) return;
        _model.SelectedRow = null;
    }

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is not null) await _model.StartAsync();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UsbProbeViewModel.IsTopologyListing)) ShowColumns();
    }

    /// <summary>Ports and devices on a bus or a hub; configurations, interfaces and descriptors inside a device.</summary>
    void ShowColumns()
    {
        if (_model is null) return;
        var wanted = _model.IsTopologyListing ? _topologyColumns : _structureColumns;
        if (Listing.Columns.SequenceEqual(wanted)) return;
        Listing.Columns.Clear();
        Listing.Columns.AddRange(wanted);
    }

    /// <summary>A row opened — double-clicked, or Enter on it — is gone into when it holds anything.</summary>
    void OnRowActivated(object? sender, NexaGridRowEventArgs e)
    {
        if (e.Item is UsbListRow row) _model?.OpenCommand.Execute(row);
    }

    /// <summary>On a row, that row's menu, the row selected first; on the blank space, the place open's.</summary>
    void OnListingContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_model is null || (e.Source as Visual)?.FindAncestorOfType<NexaGridColumnHeader>(includeSelf: true) is not null) return;
        e.Handled = true;
        if (Listing.RowUnder(e.Source)?.Item is UsbListRow row)
        {
            _model.SelectedRow = row;
            PlaceMenu(row).Open(Listing);
        }
        else
        {
            _model.SelectedRow = null;
            BlankMenu().Open(Listing);
        }
    }

    /// <summary>On a node, that place's menu — without going there.</summary>
    void OnTreeContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<NexaTreeItem>(includeSelf: true)?.DataContext is not UsbTreeNode node) return;
        e.Handled = true;
        PlaceMenu(node).Open(Tree);
    }

    /// <summary>What can be done with one place: the tree node or row the menu was opened on.</summary>
    ContextMenu PlaceMenu(object target)
    {
        var model = _model!;
        var menu = new ContextMenu();
        var open = Item("UsbProbe.Menu.Open", "Usb_Menu_Open", model.OpenCommand, target, "Enter");
        open.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        menu.Items.Add(open);
        menu.Items.Add(Item("UsbProbe.Menu.OpenDevice", "Usb_Menu_OpenDevice", model.OpenDeviceCommand, target));
        menu.Items.Add(Item("UsbProbe.Menu.ReRead", "Usb_Menu_ReRead", model.ReReadCommand, target));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("UsbProbe.Menu.CopyPath", "Usb_Menu_CopyPath", model.CopyPathCommand, target));
        menu.Items.Add(Item("UsbProbe.Menu.CopyInstanceId", "Usb_Menu_CopyInstanceId", model.CopyInstanceIdCommand, target));
        menu.Items.Add(Item("UsbProbe.Menu.CopyIds", "Usb_Menu_CopyIds", model.CopyIdsCommand, target));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("UsbProbe.Menu.CopyDebug", "Usb_Menu_CopyDebug", model.CopyDebugDetailsCommand, target));
        menu.Items.Add(Item("UsbProbe.Menu.SaveDebug", "Usb_Menu_SaveDebug", model.SaveDebugDetailsCommand, target));
        return menu;
    }

    /// <summary>What can be done with the place open, from the listing's blank space.</summary>
    ContextMenu BlankMenu()
    {
        var model = _model!;
        var menu = new ContextMenu();
        menu.Items.Add(Item("UsbProbe.Menu.Up", "Usb_Menu_Up", model.UpCommand, null, "Back"));
        menu.Items.Add(Item("UsbProbe.Menu.Refresh", "Usb_Menu_Refresh", model.RefreshCommand, null, "F5"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("UsbProbe.Menu.CopyPath", "Usb_Menu_CopyOpenPath", model.CopyPathCommand, null));
        return menu;
    }

    static MenuItem Item(string words, string automationId, ICommand command, object? target, string? gesture = null)
    {
        var item = new MenuItem
        {
            Header = Str.Get(words),
            Command = command,
            CommandParameter = target,
            InputGesture = gesture is null ? null : KeyGesture.Parse(gesture),
        };
        AutomationProperties.SetAutomationId(item, automationId);
        return item;
    }

    /// <summary>The page closed: the view-model lets go of the inventory and stops following the machine.</summary>
    public void Dispose()
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
            _model.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}
