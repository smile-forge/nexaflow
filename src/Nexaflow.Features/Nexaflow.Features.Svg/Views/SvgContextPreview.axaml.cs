using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Features.Svg.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Svg.Views;

/// <summary>
/// The SVG page's read-only reminder for the conversation context-preview panel. Pure XAML over the page's artwork and size — see
/// <c>SvgContextPreview.axaml</c>.
/// </summary>
[ViewFor(typeof(PagePreview<SvgViewModel>))]
public partial class SvgContextPreview : UserControl
{
    public SvgContextPreview() => InitializeComponent();

    public SvgContextPreview(PagePreview<SvgViewModel> preview) : this() => DataContext = preview.Page;
}
