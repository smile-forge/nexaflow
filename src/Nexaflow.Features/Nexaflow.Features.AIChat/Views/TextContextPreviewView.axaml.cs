using Avalonia.Controls;
using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.AIChat.Views;

/// <summary>
/// Draws a <see cref="TextContextPreview"/> in the conversation's preview panel: the page's summary line over a scrollable snippet of its
/// text. Fresh and cheap for each selection — a page's own view is already on its tab and cannot be shown here too.
/// </summary>
[ViewFor(typeof(TextContextPreview))]
internal partial class TextContextPreviewView : UserControl
{
    public TextContextPreviewView() => InitializeComponent();

    public TextContextPreviewView(TextContextPreview preview) : this() => DataContext = preview;
}
