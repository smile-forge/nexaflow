using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Features.UsbProbe.Views;

/// <summary>
/// The detail pane: one location's facts, and its descriptor's fields beside its bytes. The host hands it the
/// <see cref="Detail"/> to show and keeps <see cref="SelectedTab"/>, so a reader of descriptors stays on descriptors as
/// the selection moves. Its one piece of logic links the field table to the hex view: the row under the pointer tells
/// the view-model which bytes to light.
/// </summary>
public partial class UsbDetailView : UserControl
{
    public static readonly StyledProperty<UsbDetailViewModel?> DetailProperty =
        AvaloniaProperty.Register<UsbDetailView, UsbDetailViewModel?>(nameof(Detail));

    public static readonly StyledProperty<int> SelectedTabProperty =
        AvaloniaProperty.Register<UsbDetailView, int>(nameof(SelectedTab), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public UsbDetailView() => InitializeComponent();

    public UsbDetailViewModel? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public int SelectedTab
    {
        get => GetValue(SelectedTabProperty);
        set => SetValue(SelectedTabProperty, value);
    }

    void OnFieldsPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is NexaGrid fields && Detail is { } detail)
            detail.HoveredField = fields.RowUnder(e.Source)?.Item as UsbFieldRow;
    }

    void OnFieldsPointerExited(object? sender, PointerEventArgs e)
    {
        if (Detail is { } detail) detail.HoveredField = null;
    }
}
