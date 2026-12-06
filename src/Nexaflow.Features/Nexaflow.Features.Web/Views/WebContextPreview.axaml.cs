using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// The Web page's read-only reminder for the conversation context-preview panel. Pure XAML over the page's
/// snapshot and address — see <c>WebContextPreview.axaml</c>.
/// </summary>
[ViewFor(typeof(PagePreview<HtmlViewModel>))]
public partial class WebContextPreview : UserControl
{
    public WebContextPreview() => InitializeComponent();

    public WebContextPreview(PagePreview<HtmlViewModel> preview) : this() => DataContext = preview.Page;
}
