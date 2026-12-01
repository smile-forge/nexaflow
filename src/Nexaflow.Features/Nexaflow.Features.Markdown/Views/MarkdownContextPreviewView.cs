
using Nexaflow.Features.Markdown.ViewModels;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Common.Viewing;
using Nexaflow.Visuals.Text.Surface;
using System.Windows.Controls;

namespace Nexaflow.Features.Markdown.Views;

/// <summary>Draws a <see cref="MarkdownContextPreview"/>: the document rendered read-only, scrolling, its pictures found beside it.</summary>
[ViewFor(typeof(MarkdownContextPreview))]
public sealed class MarkdownContextPreviewView : ContentControl
{
    public MarkdownContextPreviewView(MarkdownContextPreview preview) => Content = new NexaTextSurface
    {
        Document                    = new EditedDocument(preview.Markdown),
        Pictures                    = preview.Pictures,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
}
