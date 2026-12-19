using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>One ask's pictures as they arrive, to choose from — in the layers panel for a canvas, above the picture for a batch
/// Gen Image drew for a folder: bound to a <see cref="VariationStrip"/>.</summary>
[ViewFor(typeof(VariationStrip))]
public partial class VariationStripView : UserControl
{
    public VariationStripView() => InitializeComponent();
}
