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
    /// <paramref name="tree"/> held under a top standing for nothing: what a slice or a frame is put down as by
    /// a mount, whose top no question of the layout meets — so the tree's own top is met where it would be had it been laid there.
    /// </summary>
    public static LayoutTree Mountable(LayoutTree tree)
    {
        var held = new LayoutBuilder(tree.Medium);
        held.Open(OdtPieceKinds.Slice, stops: LayoutStops.None);
        held.Graft(tree);
        held.Close();

        return held.Seal();
    }

    /// <summary>Where each part laid from <see cref="From"/> stands in <see cref="Now"/> — found the one way for every slice of the block put down through it.</summary>
    public MovedParts Parts => _parts ??= new MovedParts(From, Now);

    private MovedParts? _parts;

    /// <summary>The same move: from the same block, as it read then, to the same block, as it reads now — however much either has found.</summary>
    public bool Equals(OdtMove? other) =>
        other is not null && EqualityComparer<ContentPart>.Default.Equals(From, other.From) && EqualityComparer<ContentPart>.Default.Equals(Now, other.Now);

    public override int GetHashCode() => HashCode.Combine(From, Now);
}
