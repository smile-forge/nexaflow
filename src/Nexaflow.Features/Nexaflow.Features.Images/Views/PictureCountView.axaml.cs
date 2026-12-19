using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>How many pictures one ask draws — in Gen Image's options and beside the canvas's AI edits: bound to a
/// <see cref="PictureCount"/>.</summary>
[ViewFor(typeof(PictureCount))]
public partial class PictureCountView : UserControl
{
    public PictureCountView() => InitializeComponent();
}
