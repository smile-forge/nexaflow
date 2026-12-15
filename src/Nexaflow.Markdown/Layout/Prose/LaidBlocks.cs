
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Maths;
using Nexaflow.Markdown.Pipeline;


namespace Nexaflow.Markdown.Layout.Prose;

/// <summary>
/// Which blocks of a document read exactly as they did the last time it was read, and what each was laid as then — hung
/// on the document by <see cref="WithUnchanged"/>, so the builder has one question to ask of a block and nothing
/// to work out.
///
/// <para>
/// A block that reads as it did is laid as it was: the same words at the same room make the same lines, and every
/// language inside it the same picture. So the layout it was given is set down again rather than laid again, and a key
/// typed in one paragraph lays that paragraph.
/// </para>
/// </summary>
internal sealed class LaidBlocks
{
    /// <summary>
    /// What was laid for each block, by where the block comes among the document's parts — which is all that settles which block
    /// it is. Not by the node: what another language wrote inside a block is put in it after this is said
    /// (the engine), which makes the block a node of its own and leaves it the block it was.
    /// </summary>
    private readonly LaidBlock?[] _blocks;

    /// <summary>Nothing said yet of a document of <paramref name="count"/> parts.</summary>
    public LaidBlocks(int count) => _blocks = count == 0 ? [] : new LaidBlock?[count];

    /// <summary>What was laid for the block that is the document's part <paramref name="at"/> — null for one never read.</summary>
    public LaidBlock? For(int at) => (uint)at < (uint)_blocks.Length ? _blocks[at] : null;

    /// <summary>Says the block that is the document's part <paramref name="at"/> carries <paramref name="laid"/>.</summary>
    public void Add(int at, LaidBlock laid) => _blocks[at] = laid;

    /// <summary>
    /// What this says of a document, said of the one <paramref name="changes"/> made of it, of <paramref name="count"/> parts: each part the
    /// changes left alone carries what it carried, wherever they moved it, and every part they made again carries nothing yet.
    /// </summary>
    public LaidBlocks FollowedBy(int count, IReadOnlyList<ChildChange> changes)
    {
        var made = new LaidBlocks(count);
        var (now, was) = (0, 0);

        foreach (var change in changes)
        {
            this.CopyTo(made, was, now, change.At - now);
            was += change.At - now + change.Removed;
            now = change.At + change.Inserted;
        }

        this.CopyTo(made, was, now, count - now);
        return made;
    }

    /// <summary>Carries <paramref name="length"/> parts' worth from <paramref name="was"/> here to <paramref name="now"/> in <paramref name="into"/>, as far as both hold them.</summary>
    private void CopyTo(LaidBlocks into, int was, int now, int length)
    {
        var copied = Math.Min(length, Math.Min(_blocks.Length - was, into._blocks.Length - now));
        if (copied > 0) Array.Copy(_blocks, was, into._blocks, now, copied);
    }

    /// <summary>What a document's reading says about its blocks, or null where nothing kept anything — found among the nodes, from the last, where it is hung.</summary>
    public static LaidBlocks? Of(ContentPart root)
    {
        var children = root.Node.Children;
        for (var at = children.Count - 1; at >= 0; at--)
        {
            if (children[at].Kind != WithUnchanged.Kind) continue;

            foreach (var held in children[at].Children)
                if (held.Held is LaidBlocks laid) return laid;
        }

        return null;
    }
}

/// <summary>
/// What one block was laid as, carried from one reading to the next for as long as the block reads the same. Filled by
/// the builder that lays it: the reading only says which block carries which.
/// </summary>
internal sealed class LaidBlock
{
    private int? _shape;
    private ContentNode? _block;

    /// <summary>One for a block saying what <paramref name="shape"/> hashes.</summary>
    public LaidBlock(int shape) => _shape = shape;

    /// <summary>One for <paramref name="block"/>, what it says hashed only when asked — when the reading holding it leaves, if ever.</summary>
    public LaidBlock(ContentNode block) => _block = block;

    /// <summary>
    /// What its block says, hashed (<see cref="WithUnchanged"/>): only a block saying the same takes it over, so it stays true of every block
    /// it is carried to, and a block handed over is matched by it without being walked again.
    /// </summary>
    public int Shape
    {
        get
        {
            if (_shape is { } shape) return shape;

            _shape = shape = WithUnchanged.Shaped(_block!);
            _block = null;
            return shape;
        }
    }

    /// <summary>Whether what its block says has been hashed yet (<see cref="Shape"/>).</summary>
    public bool HasShape => _shape is not null;

    /// <summary>The layout this block was last given, or null where it has not been laid — or was laid as it was written.</summary>
    public KeptLaying? Last { get; set; }

    /// <summary>
    /// Where this block is a line whose line end closes what is written, the line after it as it was last laid — kept with the line it
    /// follows, since it reads the same as long as that line does — or null.
    /// </summary>
    public KeptLaying? Closing { get; set; }
}

/// <summary>
/// A block's layout as it was made: its tree, standing at the top of its own frame, how far down and across it reached,
/// what the languages inside it could not read, and what it was laid for.
/// </summary>
/// <param name="Part">The block as the reading it was laid from had it — what every piece's part is found again from.</param>
/// <param name="Slides">How far along each box it set slid sideways was slid as it was laid, by what the host knows each by.</param>
/// <param name="Painted">How the block's own piece is painted — the picture it keeps once painted — where the tree is put down inside one.</param>
internal sealed record KeptLaying(ContentPart Part, LayoutTree Tree, double Height, double Reach,
                              IReadOnlyList<LayoutDiagnostic> Trouble, double Room, bool IsReadOnly,
                              IReadOnlyList<(object Reader, double At)>? Slides = null, int TabWidth = 0, bool ShowsWhitespace = false,
                              LayoutPaint? Painted = null)
{
    /// <summary>
    /// What the languages inside the block said, as the block reads now — <paramref name="now"/> being the block it was laid from, or one read again
    /// as it was, as a later reading reads it — or null where a part one of them names cannot be found again, so the block is laid afresh. Everything else it holds is
    /// found again only when asked after, through the mount it is put down in (<see cref="LayoutMount(LayoutTree, ContentPart, ContentPart)"/>).
    /// </summary>
    public IReadOnlyList<LayoutDiagnostic>? TroubleAt(ContentPart now) => Trouble.Count == 0 ? Trouble : TroubleMovedBy(new MovedParts(Part, now));

    /// <summary>What the languages inside the block said, each moved as <paramref name="moved"/> moves its part — null where one cannot be found again.</summary>
    private List<LayoutDiagnostic>? TroubleMovedBy(MovedParts moved)
    {
        var trouble = new List<LayoutDiagnostic>(Trouble.Count);
        foreach (var said in Trouble)
        {
            if (!moved.Try(said.Part, out var part)) return null;
            trouble.Add(said with { Start = said.Start + moved.By, Part = part });
        }

        return trouble;
    }

    /// <summary>Whether every box it set slid sideways is slid where it was as it was laid, as <paramref name="slid"/> says each is now.</summary>
    public bool SlidAsLaid(Func<object, double> slid)
    {
        foreach (var (reader, at) in Slides ?? [])
            if (slid(reader) != at) return false;

        return true;
    }

    /// <summary>
    /// The tree as laid, put down for <paramref name="now"/> — the block it was laid from, or one read again as it was, as a later reading reads it — with only its own
    /// pieces said again, and every tree mounted in it put down again lazily (<see cref="LayoutMount(LayoutMount, ContentPart, ContentPart)"/>):
    /// each part a mounted tree names is found in <paramref name="now"/> only when it is asked after. So a block kept from one laying to the next
    /// costs a step for each of its own pieces — a paragraph's lines, a table's rows — not one for everything it holds. Null where one of its own
    /// pieces cannot be found again, so the block is laid afresh.
    /// </summary>
    public (LayoutTree Tree, List<LayoutDiagnostic> Trouble)? Placed(ContentPart now)
    {
        var moved = new MovedParts(Part, now);
        var parts = new ISourcePart?[Tree.Count];
        Dictionary<int, LayoutMount>? mounts = null;

        for (var piece = 0; piece < Tree.Count; piece++)
        {
            if (Tree.MountOf(piece) is { } mount)
            {
                (mounts ??= [])[piece] = new LayoutMount(mount, Part, now);
                continue;
            }

            if (!moved.Try(Tree.PartOf(piece), out parts[piece])) return null;
        }

        return TroubleMovedBy(moved) is { } trouble ? (Tree.Parted(parts, mounts), trouble) : null;
    }
}
