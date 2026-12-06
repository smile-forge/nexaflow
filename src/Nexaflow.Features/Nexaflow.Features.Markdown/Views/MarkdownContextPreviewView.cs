using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using Nexaflow.Features.Markdown.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Markdown.Views;

/// <summary>Draws a <see cref="MarkdownContextPreview"/>: the document rendered read-only, scrolling, its pictures found beside it.</summary>
[ViewFor(typeof(MarkdownContextPreview))]
public sealed class MarkdownContextPreviewView : ContentControl
{
    public MarkdownContextPreviewView(MarkdownContextPreview preview)
    {
        Content = new NexaTextSurface
        {
            Document                    = new EditedDocument(preview.Markdown),
            Pictures                    = preview.Pictures,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        // Copying the preview's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
    }
}
