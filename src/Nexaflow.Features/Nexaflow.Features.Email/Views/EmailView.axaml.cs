using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Email.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Email.Views;

/// <summary>
/// Draws an <see cref="EmailViewModel"/>: the Email page. What it holds here is only what the surfaces can say or do — what a search
/// finds in the body view on screen, marked there and stepped through, handed to the view-model through its hooks; the body's text
/// copied as IO.Documents writes a copy; and Ctrl+wheel zooming the body rather than scrolling it.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes, when it lets go of the view-model and the
/// message it wrote out.
/// </para>
/// </summary>
[ViewFor(typeof(EmailViewModel))]
internal partial class EmailView : UserControl, IDisposable
{
    private EmailViewModel? _model;

    public EmailView() => InitializeComponent();

    public EmailView(EmailViewModel model) : this()
    {
        _model = model;

        // Copying the body's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        // Ctrl+wheel zooms the body, ahead of the surface's own scrolling; a plain wheel still scrolls.
        AddHandler(PointerWheelChangedEvent, (_, e) => e.Handled = model.Zoom.TryWheel(e), RoutingStrategies.Tunnel);

        // Search: the surface drawing the body view on screen marks its own matches and steps through them. The view-model decides
        // which view is searched and lights the header rows and attachment tiles itself.
        model.FindInBody = (view, matcher) =>
        {
            var body = Body(view);
            body.Find(matcher.Occurrences);
            return RenderedMatch.All(body.Found.Count, body.Preview);
        };
        model.StepFoundInBody  = (view, by) => Body(view).Step(by);
        model.ClearFoundInBody = view => Body(view).Stop();

        DataContext = model;
    }

    /// <summary>The surface drawing <paramref name="view"/>.</summary>
    private NexaTextSurface Body(EmailBodyView view) => view switch
    {
        EmailBodyView.PlainText  => PlainTextBody,
        EmailBodyView.HtmlSource => HtmlSourceBody,
        _                        => RenderedBody,
    };

    /// <summary>The page closed: the view-model lets go of the message and the folder its pictures were written to.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        _model.FindInBody = null;
        _model.StepFoundInBody = null;
        _model.ClearFoundInBody = null;
        _model.Dispose();
        _model = null;
    }
}
