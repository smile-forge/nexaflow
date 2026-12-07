using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The Image page's read-only view for the conversation context-preview panel: one thumbnail per image in the tab, the current one
/// highlighted. Markup over the page's thumbnails; the code here only opens the list on the current image.
/// </summary>
[ViewFor(typeof(PagePreview<ImageViewModel>))]
public partial class ImageContextPreview : UserControl
{
    public ImageContextPreview() => InitializeComponent();

    public ImageContextPreview(PagePreview<ImageViewModel> preview) : this() => DataContext = preview.Page;

    /// <summary>Opens on the image the AI is being shown rather than the top of the set, where in a long folder it is off-screen.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is ImageViewModel page && page.CurrentIndex >= 0 && page.CurrentIndex < page.Thumbnails.Count)
            Cards.ScrollIntoView(page.CurrentIndex);
    }
}
