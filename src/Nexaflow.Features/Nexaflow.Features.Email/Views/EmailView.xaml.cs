using System;
using System.Windows.Controls;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Email.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Common.Viewing;
using Nexaflow.Visuals.Text.Surface;

namespace Nexaflow.Features.Email.Views;

[ViewFor(typeof(EmailViewModel))]
internal partial class EmailView : UserControl
{
    private readonly EmailViewModel _vm;

    public EmailView(EmailViewModel vm)
    {
        InitializeComponent();

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        _vm = vm;
        // Set the inline pictures before the Markdown binding evaluates (which happens when DataContext is assigned), so cid: images
        // show on the first render.
        MarkdownBody.Pictures = vm.MarkdownPictures;
        DataContext = vm;

        // Search collaboration: the rendered body highlights its own text; a text-source body has its match
        // selected. The VM decides which pane is active and drives the header/attachment highlights itself.
        vm.FindInRenderedBody = matcher =>
        {
            MarkdownBody.Find(matcher.Occurrences);
            return RenderedMatch.All(MarkdownBody.Found.Count, MarkdownBody.Preview);
        };
        vm.StepRenderedBody   = MarkdownBody.Step;
        vm.ClearRenderedBody  = MarkdownBody.Stop;
        vm.BodySelectionRequested += SelectInBody;
        Unloaded += (_, _) => vm.BodySelectionRequested -= SelectInBody;
    }

    // Selects a span of whichever text-source body pane is on screen, scrolling it into view.
    private void SelectInBody(int offset, int length)
    {
        var box = _vm.IsPlainTextView ? PlainTextBody
                : _vm.IsHtmlSourceView ? HtmlSourceBody
                : null;
        if (box is null) return;

        Dispatcher.BeginInvoke(() =>
        {
            var max = box.Text.Length;
            if (offset < 0 || offset > max) return;
            box.Focus();
            box.Select(offset, Math.Min(length, max - offset));
            box.ScrollToLine(box.GetLineIndexFromCharacterIndex(offset));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
