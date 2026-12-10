using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.RawTools.Views;

/// <summary>Draws a <see cref="UsbRawTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(UsbRawTool))]
public partial class UsbRawToolView : UserControl
{
    public UsbRawToolView() => InitializeComponent();

    public UsbRawToolView(UsbRawTool tool) : this() => DataContext = tool;
}
