using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.HidTools.Views;

/// <summary>Draws a <see cref="HidTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(HidTool))]
public partial class HidToolView : UserControl
{
    public HidToolView() => InitializeComponent();

    public HidToolView(HidTool tool) : this() => DataContext = tool;
}
