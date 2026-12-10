using Avalonia;
using Avalonia.Controls;
using Nexaflow.IO.Usb.Browsing;

namespace Nexaflow.Features.UsbProbe.Views;

/// <summary>A place's facts in groups, each label beside its value — on the detail pane and on a device's Overview tab alike.</summary>
public partial class UsbFactsView : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<UsbFactGroup>?> GroupsProperty =
        AvaloniaProperty.Register<UsbFactsView, IReadOnlyList<UsbFactGroup>?>(nameof(Groups));

    public UsbFactsView() => InitializeComponent();

    public IReadOnlyList<UsbFactGroup>? Groups
    {
        get => GetValue(GroupsProperty);
        set => SetValue(GroupsProperty, value);
    }
}
