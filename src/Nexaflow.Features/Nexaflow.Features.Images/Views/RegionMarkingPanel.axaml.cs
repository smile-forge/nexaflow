using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Features.Images.Views;

/// <summary>The selection made by hand, as Select and Retouch both take it, bound to the <see cref="ImageEditorViewModel"/>.</summary>
public partial class RegionMarkingPanel : UserControl
{
    public RegionMarkingPanel() => InitializeComponent();
}
