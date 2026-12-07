using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Font.Views;

/// <summary>
/// The Font page's read-only reminder for the conversation context-preview panel. Pure XAML over the page's font list — see
/// <c>FontContextPreview.axaml</c>.
/// </summary>
[ViewFor(typeof(PagePreview<FontViewModel>))]
public partial class FontContextPreview : UserControl
{
    public FontContextPreview() => InitializeComponent();

    public FontContextPreview(PagePreview<FontViewModel> preview) : this() => DataContext = preview.Page;
}
