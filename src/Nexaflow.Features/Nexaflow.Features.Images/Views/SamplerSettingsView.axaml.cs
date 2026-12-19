using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>More settings for a picture being set up — in Gen Image's options and beside the canvas's AI edits: bound to a
/// <see cref="SamplerSettings"/>.</summary>
[ViewFor(typeof(SamplerSettings))]
public partial class SamplerSettingsView : UserControl
{
    public SamplerSettingsView() => InitializeComponent();
}
