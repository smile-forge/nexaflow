using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.RawTools.Views;

/// <summary>Draws a <see cref="UsbTakeOverTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(UsbTakeOverTool))]
public partial class UsbTakeOverToolView : UserControl
{
    public UsbTakeOverToolView() => InitializeComponent();

    public UsbTakeOverToolView(UsbTakeOverTool tool) : this() => DataContext = tool;
}
