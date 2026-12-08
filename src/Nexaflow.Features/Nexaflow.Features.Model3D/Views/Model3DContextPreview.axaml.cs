using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Model3D.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Model3D.Views;

/// <summary>
/// The 3D Model page's read-only reminder for the conversation context-preview panel. Pure XAML over the page's snapshot and format — see
/// <c>Model3DContextPreview.axaml</c>.
/// </summary>
[ViewFor(typeof(PagePreview<Model3DViewModel>))]
public partial class Model3DContextPreview : UserControl
{
    public Model3DContextPreview() => InitializeComponent();

    public Model3DContextPreview(PagePreview<Model3DViewModel> preview) : this() => DataContext = preview.Page;
}
