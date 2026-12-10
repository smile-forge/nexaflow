using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.PortableTools.Views;

/// <summary>Draws a <see cref="PortableDeviceTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(PortableDeviceTool))]
public partial class PortableDeviceToolView : UserControl
{
    public PortableDeviceToolView() => InitializeComponent();

    public PortableDeviceToolView(PortableDeviceTool tool) : this() => DataContext = tool;
}
