using Avalonia.Controls;
using Nexaflow.Features.Audio.ViewModels;
using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Audio.Views;

/// <summary>
/// The Audio page's read-only reminder for the conversation context-preview panel. Markup over the page's now-playing state — see
/// <c>AudioContextPreview.axaml</c>.
/// </summary>
[ViewFor(typeof(PagePreview<AudioViewModel>))]
public partial class AudioContextPreview : UserControl
{
    public AudioContextPreview() => InitializeComponent();

    public AudioContextPreview(PagePreview<AudioViewModel> preview) : this() => DataContext = preview.Page;
}
