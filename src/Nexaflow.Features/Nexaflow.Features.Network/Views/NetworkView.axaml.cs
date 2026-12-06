using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.Network.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Network.Views;

/// <summary>
/// Draws a <see cref="NetworkViewModel"/>: the discovery page. What it holds here is only what the grid and the layout can't
/// bind — letting the selected row go on a second click, and how wide the reader made the panel.
/// </summary>
[ViewFor(typeof(NetworkViewModel))]
public partial class NetworkView : UserControl
{
    /// <summary>How wide the panel first opens.</summary>
    private const double OpeningPanelWidth = 360;

    /// <summary>The panel's width as the reader last left it, so it survives moving between devices and closing.</summary>
    private double _panelWidth = OpeningPanelWidth;

    private NetworkViewModel? _model;

    /// <summary>The panel's column, the last of the panes.</summary>
    private ColumnDefinition PanelColumn => Panes.ColumnDefinitions[^1];

    public NetworkView()
    {
        InitializeComponent();
        DeviceList.AddHandler(PointerPressedEvent, OnDevicePressed, RoutingStrategies.Tunnel);
    }

    public NetworkView(NetworkViewModel model) : this() => DataContext = model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as NetworkViewModel;
        if (_model is not null) _model.PropertyChanged += OnModelChanged;

        SizePanel();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NetworkViewModel.IsPanelOpen)) SizePanel();
    }

    /// <summary>
    /// Opens the panel's column to the width the reader chose, or closes it to nothing.
    /// </summary>
    /// <remarks>
    /// A column keeps its width whatever its child does, so hiding the panel alone would leave a blank band the width of the
    /// panel — which reads as an empty pane rather than as no pane. A drag on the splitter sets the column's width, so the
    /// width is read back from it as the panel closes.
    /// </remarks>
    private void SizePanel()
    {
        if (_model?.IsPanelOpen == true)
        {
            PanelColumn.Width = new GridLength(_panelWidth);
            return;
        }

        if (PanelColumn.ActualWidth > 0) _panelWidth = PanelColumn.ActualWidth;
        PanelColumn.Width = new GridLength(0);
    }

    /// <summary>
    /// Clicking the row that is already chosen lets it go, and the panel with it.
    /// </summary>
    /// <remarks>
    /// A grid will not do this on its own: once something is selected, clicking it again is a no-op, so the only way back to
    /// nothing selected is a modifier nobody tries. Heard as the press tunnels down, before the row selects itself, and left
    /// alone for every other row so the ordinary select still happens.
    /// </remarks>
    private void OnDevicePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_model?.Selected is not { } selected || e.KeyModifiers != KeyModifiers.None) return;
        if (!e.GetCurrentPoint(DeviceList).Properties.IsLeftButtonPressed || e.Source is not StyledElement hit) return;

        if (PointerMenus.ItemUnder<DataGridRow>(hit, DeviceList) is { DataContext: DeviceRow row } && ReferenceEquals(row, selected))
        {
            _model.Selected = null;
            e.Handled = true;
        }
    }
}
