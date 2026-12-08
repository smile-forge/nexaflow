using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Video.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The Video page's read-only reminder for the conversation context-preview panel. Pure markup over the page's poster frame and
/// duration — see <c>VideoContextPreview.axaml</c>.
/// </summary>
[ViewFor(typeof(PagePreview<VideoViewModel>))]
public partial class VideoContextPreview : UserControl
{
    public VideoContextPreview() => InitializeComponent();

    public VideoContextPreview(PagePreview<VideoViewModel> preview) : this() => DataContext = preview.Page;
}
