using Avalonia.Controls;

using Nexaflow.Features.Markdown.ViewModels;

namespace Nexaflow.Features.Markdown.Views;

/// <summary>
/// The columns the two halves of a Markdown page stand in — raw source on the left, the drag handle, the rendered document on the right, the
/// order the split reads in and the order they keep when one of them has the pane to itself — given the widths a view mode wants. A hidden
/// half's column goes to nothing as well as the half, so the one showing gets the whole width rather than its share of it; and the split's
/// ratio is kept while it is not showing, so coming back to the split lands where the handle was left rather than at half and half.
/// </summary>
/// <param name="source">The raw source's column.</param>
/// <param name="handle">The drag handle's column, between them.</param>
/// <param name="rendered">The rendered document's column.</param>
internal sealed class SplitColumns(ColumnDefinition source, ColumnDefinition handle, ColumnDefinition rendered)
{
    private static readonly GridLength Gone = new(0);
    private static readonly GridLength Whole = new(1, GridUnitType.Star);

    /// <summary>What the columns were last laid out for. The markup starts them on <see cref="MarkdownViewMode.Rendered"/>.</summary>
    public MarkdownViewMode LaidOut { get; private set; } = MarkdownViewMode.Rendered;

    /// <summary>The split's shares, as the handle was left.</summary>
    private GridLength _sourceShare = Whole;
    private GridLength _renderedShare = Whole;

    /// <summary>Gives the columns the widths <paramref name="mode"/> wants: one half filling the pane, or both either side of the handle.</summary>
    public void LayOut(MarkdownViewMode mode)
    {
        if (mode == LaidOut) return;

        if (LaidOut is MarkdownViewMode.Split)
        {
            _sourceShare   = source.Width;
            _renderedShare = rendered.Width;
        }
        LaidOut = mode;

        source.Width = mode switch
        {
            MarkdownViewMode.Source => Whole,
            MarkdownViewMode.Split  => _sourceShare,
            _                       => Gone,
        };
        rendered.Width = mode switch
        {
            MarkdownViewMode.Rendered => Whole,
            MarkdownViewMode.Split    => _renderedShare,
            _                         => Gone,
        };
        handle.Width = mode is MarkdownViewMode.Split ? GridLength.Auto : Gone;
    }
}
