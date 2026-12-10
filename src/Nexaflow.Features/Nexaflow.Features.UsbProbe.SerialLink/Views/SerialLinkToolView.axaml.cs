using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.SerialLink.Views;

/// <summary>Draws a <see cref="SerialLinkTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(SerialLinkTool))]
public partial class SerialLinkToolView : UserControl
{
    public SerialLinkToolView() => InitializeComponent();

    public SerialLinkToolView(SerialLinkTool tool) : this() => DataContext = tool;
}
