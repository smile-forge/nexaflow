using Avalonia.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.UsbProbe.AudioTools.Views;

/// <summary>Draws an <see cref="AudioInputTool"/> inside its tile on the device page.</summary>
[ViewFor(typeof(AudioInputTool))]
public partial class AudioInputToolView : UserControl
{
    public AudioInputToolView() => InitializeComponent();

    public AudioInputToolView(AudioInputTool tool) : this() => DataContext = tool;
}
