using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// Where what a kept laying was laid from now stands: <paramref name="From"/>, the block as it read when it was laid, and <paramref name="Now"/>,
/// the same block as it reads now — written and worked out exactly as it was, standing wherever the changes since have put it.
/// </summary>
internal sealed record OdtMove(ContentPart From, ContentPart Now)
{
    /// <summary>How far along it now stands from where it was laid.</summary>
    public int By => Now.Start - From.Start;

    /// <summary>
    /// <paramref name="tree"/> held under a top standing for nothing, which keeps the picture it is painted as: what a slice or a frame is put down as by
    /// a mount, whose top no question of the layout meets — so the tree's own top is met where it would be had it been laid there.
    /// </summary>
    public static LayoutTree Mountable(LayoutTree tree)
    {
        var held = new LayoutBuilder(tree.Medium);
        held.Open(OdtPieceKinds.Slice, stops: LayoutStops.None, paints: new LayoutPaint(Kept: new LayoutKept()));
        held.Graft(tree);
        held.Close();

        return held.Seal();
    }
}
