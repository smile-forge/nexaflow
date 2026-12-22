using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// How a tree laid once, wherever it goes, is made of others laid under one another — kept beside the tree, so that where it is put down on a page
/// what it holds can be stood on the page's whole pixels, as Word draws it (<see cref="DocxBlockLaying.Stood(LayoutTree, LayoutPoint)"/>).
/// </summary>
internal abstract record DocxArranged
{
    private static readonly ConditionalWeakTable<LayoutTree, DocxArranged> Trees = [];

    /// <summary>Notes that <paramref name="tree"/> is arranged so.</summary>
    public void Arranges(LayoutTree tree) => Trees.AddOrUpdate(tree, this);

    /// <summary>How <paramref name="tree"/> is arranged, or null for one that holds nothing to stand apart.</summary>
    public static DocxArranged? Of(LayoutTree tree) => Trees.TryGetValue(tree, out var arranged) ? arranged : null;
}

/// <summary>Blocks laid one under another — what a cell holds — each of them where it stands, in the order the tree mounts them.</summary>
internal sealed record DocxStack(IReadOnlyList<DocxStackedBlock> Blocks) : DocxArranged;

/// <summary>One block of a stack.</summary>
/// <param name="Top">How far down the stack its room starts, above the space before it.</param>
/// <param name="Before">The space before it that the block above has not left already.</param>
/// <param name="After">The space after it.</param>
internal readonly record struct DocxStackedBlock(double Top, double Before, double After);

/// <summary>A table's rows laid one under another, <paramref name="Room"/> wide.</summary>
internal sealed record DocxRowsStacked(DocxTableLaid Laid, double Room) : DocxArranged;
