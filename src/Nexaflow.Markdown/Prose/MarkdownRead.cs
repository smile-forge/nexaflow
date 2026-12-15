using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Prose;

/// <summary>
/// A stretch of a markdown document as one reading read it (<see cref="MarkdownReading"/>): its blocks, each of the document's own an origin its
/// pieces count from saying no place of its own, and for each block what stands in front of it on its line where a reading of the document could
/// start at it — so a reading again after a change starts at the nearest such block before the change, and joins on where one stands past it.
///
/// <para>
/// Carried through whatever rebuilds it holding as many pieces — a body made to stand for the document's characters where it was read — since what a
/// reading of it can start from is what it was read as; anything rebuilding it into other pieces makes a plain block of it.
/// </para>
/// </summary>
internal sealed class MarkdownRead : BlockNode
{
    /// <param name="blocks">The blocks read, and what stands between them.</param>
    /// <param name="offset">Where the stretch starts in the reading holding it.</param>
    /// <param name="leads">For each of <paramref name="blocks"/>, what a reading starting at it starts after — see <see cref="Leads"/>.</param>
    /// <param name="stopped">Where the reading stopped short of the end of what it was handed, or null where it read to the end.</param>
    /// <param name="ended">What stands in front of the block it stopped at, on that block's line.</param>
    public MarkdownRead(ContentNode[] blocks, int? offset, string?[] leads, int? stopped, string? ended)
        : base(new BlockNode(MarkdownParser.Language, blocks, offset: offset))
    {
        this.Leads = leads;
        this.Stopped = stopped;
        this.Ended = ended;
    }

    private MarkdownRead(BlockNode shape, MarkdownRead read)
        : base(shape)
    {
        this.Leads = read.Leads;
        this.Stopped = read.Stopped;
        this.Ended = read.Ended;
    }

    /// <summary>
    /// For each block, what stands in front of it on its line where a reading could start at it — a block a line started with nothing but the
    /// document open behind it — and null where none can; null for the first, which a reading of the stretch starts at after whatever the
    /// stretch starts after.
    /// </summary>
    public string?[] Leads { get; }

    /// <summary>Where the reading stopped, short of the end of what it was handed — null where it read to the end.</summary>
    public int? Stopped { get; }

    /// <summary>What stands in front of the block it stopped at on that block's line — what a reading on from there starts after.</summary>
    public string? Ended { get; }

    /// <inheritdoc/>
    protected override BlockNode Retyped(BlockNode shape) => shape.Children.Count == this.Leads.Length ? new MarkdownRead(shape, this) : shape;
}
