using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.WindowsApps.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.WindowsApps.Views;

/// <summary>
/// Draws a <see cref="WindowsAppsViewModel"/>: the installed-apps page. What it holds here is only what the grid and the
/// layout cannot bind — the grid's selection pushed to the page, the one row menu opened from a right-click or a row's ⋯ on
/// the row it is about, and how wide the reader made the Advanced options pane.
/// </summary>
[ViewFor(typeof(WindowsAppsViewModel))]
public partial class WindowsAppsView : UserControl
{
    /// <summary>How wide the Advanced options pane first opens.</summary>
    private const double OpeningPaneWidth = 400;

    /// <summary>The narrowest the pane's column may be dragged while it is open.</summary>
    private const double NarrowestPane = 280;

    /// <summary>The pane's width as the reader last left it, so it survives closing and opening again.</summary>
    private double _paneWidth = OpeningPaneWidth;

    private WindowsAppsViewModel? _model;

    /// <summary>The pane's column, the last of the panes.</summary>
    private ColumnDefinition PaneColumn => Panes.ColumnDefinitions[^1];

    public WindowsAppsView()
    {
        InitializeComponent();
        AppList.SelectionChanged += (_, _) => _model?.SetSelection(AppList.SelectedItems.OfType<InstalledAppItem>().ToList());

        AppList.AddHandler(ContextRequestedEvent, OnListContextRequested, RoutingStrategies.Tunnel);
        AppList.AddHandler(Button.ClickEvent, OnRowMenuClick);
        if (AppList.ContextMenu is { } menu) menu.Closed += (_, _) => PlaceMenuAtPointer(menu);
    }

    public WindowsAppsView(WindowsAppsViewModel model) : this() => DataContext = model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as WindowsAppsViewModel;
        if (_model is not null) _model.PropertyChanged += OnModelChanged;

        SizePane();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WindowsAppsViewModel.IsAdvancedOpen)) SizePane();
    }

    /// <summary>
    /// Opens the pane's column to the width the reader chose, or closes it to nothing.
    /// </summary>
    /// <remarks>
    /// A column keeps its width whatever its child does, so hiding the pane alone would leave a blank band the pane's width.
    /// A drag on the splitter sets the column's width, so the width is read back from it as the pane closes.
    /// </remarks>
    private void SizePane()
    {
        if (_model?.IsAdvancedOpen == true)
        {
            PaneColumn.MinWidth = NarrowestPane;
            PaneColumn.Width    = new GridLength(_paneWidth);
            return;
        }

        if (PaneColumn.ActualWidth > 0) _paneWidth = PaneColumn.ActualWidth;
        PaneColumn.MinWidth = 0;
        PaneColumn.Width    = new GridLength(0);
    }

    // ── The row menu ──────────────────────────────────────────────────────────

    /// <summary>
    /// The menu is about a row. Opened over one, it selects that row first — unless the row is already among several selected,
    /// which keep their selection, as Explorer does — so what the menu does is done to the row it was opened on. Opened over no
    /// row (the header, the space under the last row) it opens nothing, and nor does the keyboard's menu key while no row is
    /// selected.
    /// </summary>
    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (AppList.RowUnder(e.Source)?.Item is InstalledAppItem item)
        {
            if (!AppList.SelectedItems.Contains(item)) AppList.SelectedItem = item;
            return;
        }

        var overNoRow = e.TryGetPosition(AppList, out _);
        if (overNoRow || _model?.SelectedApp is null) e.Handled = true;
    }

    /// <summary>
    /// A row's ⋯ selects its row and drops the grid's menu below the button. The button takes the press itself, so the
    /// grid never selects the row on its own.
    /// </summary>
    private void OnRowMenuClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { DataContext: InstalledAppItem item } button || !button.Classes.Contains("rowMenu")) return;
        if (AppList.ContextMenu is not { } menu) return;

        AppList.SelectedItem  = item;
        menu.PlacementTarget  = button;
        menu.Placement        = PlacementMode.BottomEdgeAlignedRight;
        menu.Open(AppList);
        e.Handled = true;
    }

    /// <summary>After a ⋯ opened it, the menu goes back to opening where the pointer right-clicks.</summary>
    private static void PlaceMenuAtPointer(ContextMenu menu)
    {
        menu.PlacementTarget = null;
        menu.Placement       = PlacementMode.Pointer;
    }
}
