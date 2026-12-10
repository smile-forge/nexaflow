using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Writing.Views;

/// <summary>Draws a <see cref="WritingContextPreview"/>: the document rendered read-only, scrolling, its pictures found beside it.</summary>
[ViewFor(typeof(WritingContextPreview))]
public sealed class WritingContextPreviewView : ContentControl
{
    public WritingContextPreviewView(WritingContextPreview preview)
    {
        Content = new NexaTextSurface
        {
            Document                    = new EditedDocument(preview.Source),
            WrittenIn                   = preview.WrittenIn,
            Pictures                    = preview.Pictures,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        // Copying the preview's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
    }
}
