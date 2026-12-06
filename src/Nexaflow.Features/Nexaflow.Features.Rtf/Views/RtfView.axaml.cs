using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Rtf.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Rtf.Views;

/// <summary>
/// Draws a <see cref="RtfViewModel"/>: the rich-text page — the document on its own paper, read-only, drawn by the shared surface. What
/// it holds here is only what the surface alone can do: find and light up its own drawn words for the page's search, lay the document out
/// for paper, place a copy on the clipboard as IO.Documents writes one, send the links the document holds to the shell, and take Ctrl+wheel
/// as a zoom rather than a scroll.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes: the file is read the first time it is shown,
/// watched while it is on screen, and the view-model let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(RtfViewModel))]
public partial class RtfView : UserControl, IDisposable
{
    private readonly RtfViewModel? _model;

    public RtfView() => InitializeComponent();

    public RtfView(RtfViewModel model) : this()
    {
        _model = model;

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        // Set before the binding first draws the document, so a picture written relative to it shows from the start.
        Surface.Pictures = model.Pictures;
        DataContext = model;

        // A link out of the document is the shell's to route. Unhandled leaves it to open the way any other link does.
        Surface.LinkNavigate += (_, e) => e.Handled = model.FollowLink(e.Url);

        // Search: the surface finds and lights up its own drawn words, and says where they stand for the strip beside it.
        model.FindInDocument = matcher =>
        {
            Surface.Find(matcher.Occurrences);
            return RenderedMatch.All(Surface.Found.Count, Surface.Preview);
        };
        model.StepDocument = Surface.Step;
        model.ClearDocument = Surface.Stop;
        model.DocumentMarkPositions = Surface.SearchMarkPositions;

        // What is printed is the document as the surface draws it, in the faces, pictures and colours it is drawn with.
        model.Printable = () => Surface.Printable(model.FileName);

        // Ctrl+wheel zooms the document, ahead of the surface's own scrolling; a plain wheel still scrolls.
        Surface.AddHandler(PointerWheelChangedEvent, OnSurfaceWheel, RoutingStrategies.Tunnel);
    }

    /// <summary>On screen: the file is read the first time, and its watch is let go of while the page is away.</summary>
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is null) return;

        await _model.LoadAsync();
        if (IsLoaded) _model.OnScreen(true);
    }

    /// <summary>Off screen — another tab in front, or moving to another pane: a change to the file waits until the page is back.</summary>
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _model?.OnScreen(false);
    }

    private void OnSurfaceWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is not null) e.Handled = _model.Zoom.TryWheel(e);
    }

    /// <summary>The page closed: the view-model lets go of the file's watch and the hooks it was handed into the surface.</summary>
    public void Dispose()
    {
        _model?.Dispose();
        GC.SuppressFinalize(this);
    }
}
