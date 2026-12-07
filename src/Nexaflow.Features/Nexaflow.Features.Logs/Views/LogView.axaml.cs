using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Nexaflow.Features.Logs.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Logs.Views;

/// <summary>
/// Draws a <see cref="LogViewModel"/>: the log viewer's page. Thin: the surface draws the view-model's log through the view-model's editor,
/// and the line-picking strip beside it picks lines out of the view-model. What it holds here is only what the controls cannot bind — a copy
/// of the log's text placed on the clipboard as IO.Documents writes one, and Ctrl+wheel zooming the page rather than scrolling it.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes: the log is read the first time it is shown,
/// watched while it is on screen, and the view-model let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(LogViewModel))]
public partial class LogView : UserControl, IDisposable
{
    private readonly LogViewModel? _model;

    public LogView() => InitializeComponent();

    public LogView(LogViewModel model) : this()
    {
        _model = model;

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        DataContext = model;

        // Ctrl+wheel zooms the log, ahead of the surface's own scrolling; a plain wheel still scrolls.
        Surface.AddHandler(PointerWheelChangedEvent, OnSurfaceWheel, RoutingStrategies.Tunnel);
    }

    /// <summary>On screen: the log is read the first time, and what changed in it while the page was away is taken up.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is null) return;

        _model.OnScreen(true);
        _ = _model.EnsureLoadedAsync();
    }

    /// <summary>Off screen — another tab in front, or moving to another pane: a change to the log waits until the page is back.</summary>
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        _model?.OnScreen(false);
    }

    private void OnSurfaceWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is not null) e.Handled = _model.Zoom.TryWheel(e);
    }

    /// <summary>The page closed: the view-model lets go of the log, its watch and its search.</summary>
    public void Dispose()
    {
        _model?.Dispose();
        GC.SuppressFinalize(this);
    }
}
