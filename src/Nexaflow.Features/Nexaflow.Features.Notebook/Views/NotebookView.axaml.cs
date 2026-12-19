using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Notebook.Models;
using Nexaflow.Features.Notebook.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Notebook.Views;

/// <summary>
/// Draws a <see cref="NotebookViewModel"/>: the Notebook page. What it holds here is what only the controls can do — bringing a cell into
/// view, which the list makes only once it is near the screen; going to a search's match inside it; the outline's click and Enter; the copy
/// written as IO.Documents writes one; and Ctrl+wheel zooming the cells rather than scrolling them.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes: the notebook is read the first time it is shown,
/// and the view-model let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(NotebookViewModel))]
public partial class NotebookView : UserControl, IDisposable
{
    /// <summary>Room left above a cell brought to the top, so it does not sit hard against the page's edge.</summary>
    private const double Headroom = 8;

    private readonly NotebookViewModel? _model;

    public NotebookView() => InitializeComponent();

    public NotebookView(NotebookViewModel model) : this()
    {
        _model = model;

        // Copying any cell's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        model.CellShowRequested += ShowCell;
        model.HitShowRequested  += ShowHit;

        // Ctrl+wheel zooms the cells, ahead of the list's own scrolling; a plain wheel still scrolls.
        AddHandler(PointerWheelChangedEvent, (_, e) => e.Handled = model.Zoom.TryWheel(e), RoutingStrategies.Tunnel);

        // An outline line goes to its cell on a click, or on Enter once the arrow keys have reached it; walking the list moves nothing.
        OutlineList.Tapped += (_, e) =>
        {
            if (e.Source is StyledElement { DataContext: NotebookOutlineEntry entry }) model.ShowOutlineEntryCommand.Execute(entry);
        };
        OutlineList.AddHandler(KeyDownEvent, OnOutlineKeyDown, RoutingStrategies.Tunnel);

        Loaded += (_, _) => _ = model.EnsureLoadedAsync();
        DataContext = model;
    }

    private void OnOutlineKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || OutlineList.SelectedItem is not NotebookOutlineEntry entry) return;

        _model?.ShowOutlineEntryCommand.Execute(entry);
        e.Handled = true;
    }

    /// <summary>
    /// Brings cell <paramref name="index"/> to the top of the page. The list makes a cell only near the screen, so it is first scrolled into
    /// view — made, and laid out at its true height — and then, once laid out, stood at the top.
    /// </summary>
    private void ShowCell(int index)
    {
        CellList.ScrollIntoView(index);
        Dispatcher.UIThread.Post(() =>
        {
            if (CellList.ContainerFromIndex(index) is not Control cell || cell.TranslatePoint(default, CellList) is not { } top) return;
            CellScroller.Offset = CellScroller.Offset.WithY(Math.Max(0, top.Y + CellList.Margin.Top - Headroom));
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Brings the search's current cell into view at its first match — which may be far down a long cell — picked out as a find picks one
    /// out. A cell with nothing to pick out (the agent chose it) is brought to the top instead.
    /// </summary>
    private void ShowHit(int index)
    {
        CellList.ScrollIntoView(index);
        Dispatcher.UIThread.Post(() =>
        {
            if (_model?.Cells is not { } cells || index >= cells.Count) return;
            if (cells[index].SearchSpans is [var first, ..]
                && CellList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<NexaTextSurface>().FirstOrDefault() is { } surface
                && surface.PickOut(first))
                return;

            ShowCell(index);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The page closed: the view-model lets go of this view.</summary>
    public void Dispose()
    {
        if (_model is not { } model) return;

        model.CellShowRequested -= ShowCell;
        model.HitShowRequested  -= ShowHit;
        GC.SuppressFinalize(this);
    }
}
