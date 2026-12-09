using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Features.Executable.ViewModels;
using Nexaflow.Interaction.Viewport;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Binding;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Executable.Views;

/// <summary>
/// Draws an <see cref="ExecutableViewModel"/>: the PE inspector. What it holds here is only what the controls alone can say — which
/// menu a right-click on a row, a node or a table row gets, and what it acts on; bringing a search hit into sight in whichever list,
/// tree or card holds it; the import diagram on its pan/zoom surface, its overview picture and the view kept as the graph grows; and
/// how wide the dependency detail pane was dragged, so closing and opening it keeps that.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model is let go of when the shell
/// lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(ExecutableViewModel))]
public partial class ExecutableView : UserControl, IDisposable
{
    /// <summary>Narrowest the detail pane may be dragged before it stops being readable.</summary>
    private const double DetailPaneMinWidth = 180;

    private ExecutableViewModel? _model;
    private readonly DependencyOverview _overview;

    /// <summary>Width the detail column had when it was last open — so closing and reopening the pane does not undo a drag.</summary>
    private double _detailPaneWidth = 300;

    /// <summary>How much room the diagram took when it was last laid out, so the next laying says what it gained.</summary>
    private CanvasBounds? _spread;

    public ExecutableView()
    {
        InitializeComponent();
        _overview = new DependencyOverview(DependencyDiagram);
    }

    internal ExecutableView(ExecutableViewModel model) : this()
    {
        _model      = model;
        DataContext = model;

        // Copying this page's text: placed on the clipboard as IO.Documents writes a copy.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));

        // Two independent regions on a dependency node: the body picks the module out, and two presses open it in a tab of its own;
        // the chip opens the module up in place, told straight to the graph the diagram is bound to. The diagram says which node and
        // how often it was pressed, and nothing about what either should do — a node is not a link, and opening a tab is this page's
        // to decide.
        DependencyDiagram.DataSource     = new ReflectionDataContext(model);
        DependencyViewport.Overview      = _overview;
        DependencyDiagram.PreRender     += OnDiagramLaid;
        DependencyDiagram.Selected      += OnDiagramSelected;
        DependencyDiagram.DoubleClicked += OnDiagramDoubleClicked;

        model.PropertyChanged              += OnModelPropertyChanged;
        model.ScrollToHitRequested         += OnScrollToHit;
        model.DependencyViewResetRequested += OnDependencyViewReset;

        AddHandler(ContextRequestedEvent, OnContextRequested);
        SyncDetailPane();
    }

    /// <summary>The page closed: the view-model stops its work and lets go of the binary.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        DependencyDiagram.PreRender     -= OnDiagramLaid;
        DependencyDiagram.Selected      -= OnDiagramSelected;
        DependencyDiagram.DoubleClicked -= OnDiagramDoubleClicked;
        RemoveHandler(ContextRequestedEvent, OnContextRequested);

        _model.PropertyChanged              -= OnModelPropertyChanged;
        _model.ScrollToHitRequested         -= OnScrollToHit;
        _model.DependencyViewResetRequested -= OnDependencyViewReset;
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExecutableViewModel.HasDependencySelection)) SyncDetailPane();
    }

    // ── Right-click menus ─────────────────────────────────────────────────────

    /// <summary>
    /// A right-click on a tree node, a table row or a card's row opens that kind's menu about it — and picks a node out first, so the
    /// menu acts on what was right-clicked rather than on whatever happened to be selected before.
    /// </summary>
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || e.Source is not Visual hit || MenuAt(hit) is not ({ } menu, { } about)) return;

        if (about is InspectorNode node && hit.FindAncestorOfType<NexaTree>() is { } tree) tree.SelectedNode = node;
        PointerMenus.OpenAt(menu, this, about);
        e.Handled = true;
    }

    private (ContextMenu? Menu, object? About) MenuAt(Visual hit)
    {
        for (Visual? at = hit; at is not null && !ReferenceEquals(at, this); at = at.GetVisualParent())
        {
            switch (at)
            {
                case NexaTreeItem { Node: InspectorNode node } item:
                    return (Menu(item.FindAncestorOfType<NexaTree>() switch
                    {
                        { Name: nameof(ImportTree) }     => "ImportMenu",
                        { Name: nameof(DependencyTree) } => "DependencyMenu",
                        { Name: nameof(ResourceTree) }   => "ResourceMenu",
                        _                                => "RowMenu",
                    }), node);

                case NexaGridRow { Item: InspectorRow tableRow }:
                    return (Menu("RowMenu"), tableRow);

                case Border { DataContext: InspectorRow cardRow } border when border.Classes.Contains("row"):
                    return (Menu("RowMenu"), cardRow);
            }
        }
        return (null, null);
    }

    private ContextMenu? Menu(string key) => Resources.TryGetResource(key, ActualThemeVariant, out var found) ? found as ContextMenu : null;

    // ── Search hits ───────────────────────────────────────────────────────────

    /// <summary>
    /// Brings a search hit into view. A tinted row three thousand entries down a table, or a node deep in a tree, is not a result
    /// anyone can see. Waits for layout: the hit's ancestors were opened to reveal it, and their rows are not laid out yet.
    /// </summary>
    private void OnScrollToHit(object hit) => Dispatcher.UIThread.Post(() => Reveal(hit), DispatcherPriority.Loaded);

    private void Reveal(object hit)
    {
        if (_model is not { } model) return;

        switch (hit)
        {
            case InspectorRow row when model.StringRows.Contains(row):
                StringGrid.SelectedItem = row;
                StringGrid.ScrollIntoView(row);
                break;

            case InspectorRow row when model.ExportRows.Contains(row):
                ExportGrid.SelectedItem = row;
                ExportGrid.ScrollIntoView(row);
                break;

            case InspectorRow row:
                this.GetVisualDescendants().OfType<Border>()
                    .FirstOrDefault(border => ReferenceEquals(border.DataContext, row) && border.Classes.Contains("row"))
                    ?.BringIntoView();
                break;

            case InspectorNode node:
                // Selected in the tree that holds it, which scrolls to it.
                foreach (var (tree, roots) in Trees(model))
                    if (node.TrailFrom(roots) is not null)
                    {
                        tree.SelectedNode = node;
                        break;
                    }
                break;
        }
    }

    private IEnumerable<(NexaTree Tree, IEnumerable<InspectorNode> Roots)> Trees(ExecutableViewModel model) =>
    [
        (SectionTree, model.SectionNodes),
        (ImportTree, model.ImportNodes),
        (ResourceTree, model.ResourceNodes),
        (DependencyTree, model.DependencyNodes),
    ];

    // ── The dependency diagram ────────────────────────────────────────────────

    /// <summary>The module a press on the diagram landed on, under the name the walk gave it.</summary>
    private static string? Pressed(ContentSelectionChange change) =>
        change.Picked.FirstOrDefault(pick => pick.Id is not null)?.Id;

    private void OnDiagramSelected(object? sender, ContentSelectedEventArgs e) => _model?.SelectDependency(Pressed(e.Change));

    private void OnDiagramDoubleClicked(object? sender, ContentSelectedEventArgs e) => e.Handled = _model?.OpenModule(Pressed(e.Change)) == true;

    /// <summary>
    /// "Collapse all" means start over, so the diagram forgets the folds it had opened and the node it had selected, and the next
    /// laying out is a first sight of it again — fitted, rather than compared against an extent belonging to a graph that no longer
    /// exists. Leaving the reader zoomed into a corner of a graph that is gone would be the one thing the button was meant to undo.
    /// </summary>
    private void OnDependencyViewReset()
    {
        _spread = null;
        DependencyDiagram.ResetDiagramViews();
    }

    /// <summary>
    /// The diagram says it has been laid out from inside the layout pass that laid it, and moving the view is more layout: so the
    /// view is reckoned once the pass is done.
    /// </summary>
    private void OnDiagramLaid(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(Laid, DispatcherPriority.Loaded);

    /// <summary>
    /// The diagram has been laid out again — a module opened up, or the pane resized.
    /// <para>
    /// Only the first sight of a graph is fitted — the first laying out with anything in it, not the surface's own fit of a pane that
    /// was still empty. After that the reader's zoom is
    /// theirs: opening a module is a question about one part of the graph, not a request to see the whole of it from further away,
    /// and refitting answered a question nobody asked by shrinking everything. So the view keeps its scale and moves the least that
    /// brings what appeared onto the page — which is the part they asked for.
    /// </para>
    /// </summary>
    private void Laid()
    {
        _overview.Retake();

        // Before a walk has landed there is no graph to see, only the empty diagram waiting for one; and laid out while the tree is
        // shown instead, the surface has no room to fit into. Either way the first sight is still to come.
        if (_model is not { DependencyNodes.Count: > 0 } || Spread() is not { } now
            || DependencyViewport.Bounds is not { Width: > 0, Height: > 0 }) return;

        var before = _spread;
        _spread = now;

        // A graph seen for the first time is something new, not a zoom the reader stepped through, so it lands at once.
        if (before is not { } was)
        {
            DependencyViewport.FitToContent(glide: false);
            return;
            }

        if (Appeared(was, now) is { } appeared) DependencyViewport.Reveal(appeared);
    }

    /// <summary>How much room the diagram came out needing.</summary>
    private CanvasBounds? Spread() =>
        DependencyDiagram.LaidSize is { Width: > 0, Height: > 0 } size
            ? new CanvasBounds(0, 0, size.Width, size.Height)
            : null;

    /// <summary>
    /// The band the drawing gained, or null where it did not grow. Reckoned from its own extent rather than from which node was
    /// opened: whatever the reader did, what they want to see is the part that was not there before.
    /// </summary>
    private static CanvasBounds? Appeared(CanvasBounds was, CanvasBounds now) =>
        now.MaxY > was.MaxY + 1 ? new CanvasBounds(now.MinX, was.MaxY, now.MaxX, now.MaxY)
      : now.MaxX > was.MaxX + 1 ? new CanvasBounds(was.MaxX, now.MinY, now.MaxX, now.MaxY)
      : null;

    // ── The dependency tree and the detail pane ───────────────────────────────

    /// <summary>
    /// The tree and the diagram are two views of one thing, so picking a row means the same as picking a node: both feed the detail
    /// pane rather than each answering "what is this" its own way.
    /// </summary>
    private void OnDependencyTreeSelectionChanged(object? sender, RoutedEventArgs e) =>
        _model?.SelectDependency((DependencyTree.SelectedNode as InspectorNode)?.Payload is Services.DependencyNode d ? d.Name : null);

    private void OnDependencyTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual hit || hit.FindAncestorOfType<NexaTreeItem>(includeSelf: true) is not { Node: InspectorNode node })
            return;

        _model?.ActivateDependencyNode(node);
        e.Handled = true;
    }

    /// <summary>
    /// Swaps the detail column in and out. Both the width and the floor live on the column, not on the pane inside it: the splitter
    /// resizes the column, so a width on the pane would ignore the drag and a floor on the pane would only let it overflow a column
    /// that got smaller. The floor comes off while the column is closed, or it would hold empty space open with nothing selected.
    /// </summary>
    private void SyncDetailPane()
    {
        var column = DependencyPanes.ColumnDefinitions[2];

        if (_model?.HasDependencySelection == true)
        {
            column.MinWidth = DetailPaneMinWidth;
            column.Width    = new GridLength(Math.Max(DetailPaneMinWidth, _detailPaneWidth));
            return;
        }

        if (column.ActualWidth > 0) _detailPaneWidth = column.ActualWidth;
        column.MinWidth = 0;
        column.Width    = new GridLength(0);
    }
}
