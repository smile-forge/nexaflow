using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.AudioTools.Views;

/// <summary>Draws an <see cref="AudioOutputTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(AudioOutputTool))]
public partial class AudioOutputToolView : UserControl
{
    public AudioOutputToolView() => InitializeComponent();

    public AudioOutputToolView(AudioOutputTool tool) : this() => DataContext = tool;
}
