using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// What stands in the main part before its body's first block: the part's opening line, the declaration, the document's start tag and
/// what it holds before its body — its background — and the body's start tag.
/// </summary>
internal sealed class DocxBodyHead : ContentNode
{
    public DocxBodyHead(ContentNode written, string part, DocxElement? background) : base(written)
    {
        Story = part;
        Background = background;
    }

    /// <summary>The name of the part the body is in.</summary>
    public string Story { get; }

    /// <summary>The document's background (<c>w:background</c>), or null.</summary>
    public DocxElement? Background { get; }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxBodyHead(shape, Story, Background);
}

/// <summary>What stands in the main part after its body's last block: the last section's properties, the body's and the document's end tags.</summary>
internal sealed class DocxBodyTail : ContentNode
{
    public DocxBodyTail(ContentNode written, DocxSection section) : base(written) => Section = section;

    /// <summary>How the document's last section is set — what its body's own section properties say.</summary>
    public DocxSection Section { get; }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxBodyTail(shape, Section);
}

/// <summary>
/// Everything worked out about one block of the body, gathered in the order it stands in the block — every paragraph's, run's, table's
/// and cell's look, every list's label, every section ended — so two blocks written alike are the same block only where everything worked
/// out about them is the same as well (what the engine asks before laying a block again as it was laid).
/// </summary>
internal sealed class DocxWorkedOut(IReadOnlyList<object?> facts) : IEquatable<DocxWorkedOut>
{
    public IReadOnlyList<object?> Facts { get; } = facts;

    public bool Equals(DocxWorkedOut? other)
    {
        if (other is null || Facts.Count != other.Facts.Count) return false;
        if (ReferenceEquals(this, other)) return true;

        for (var at = 0; at < Facts.Count; at++)
            if (!Equals(Facts[at], other.Facts[at])) return false;

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as DocxWorkedOut);

    public override int GetHashCode() => Facts.Count;
}

/// <summary>
/// The last of a document's own stages: the blocks of its body made blocks of the document — the parts of the reading the engine keeps or
/// lays again one by one — with what stands before and after them gathered round them (<see cref="DocxBodyHead"/>,
/// <see cref="DocxBodyTail"/>), and on each block everything worked out about it (<see cref="DocxWorkedOut"/>).
/// </summary>
internal sealed class DocxBlocks(StageMemory? memory = null) : IAstStage
{
    public static DocxBlocks Instance { get; } = new();

    /// <summary>The role what was worked out about a block is hung under.</summary>
    public const string WorkedOut = "docx-worked-out";

    public string Name => "docx:blocks";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var parts = document.Children;
        for (var at = 0; at < parts.Count; at++)
        {
            if (DocxParts.NameOf(parts[at]) is not { } name || !string.Equals(name, document.Facts.Main, StringComparison.OrdinalIgnoreCase)) continue;
            if (Spread(parts[at], name, memory) is not { } spread) return tree;

            return document.With([.. parts.Take(at), .. spread, .. parts.Skip(at + 1)]);
        }

        return tree;
    }

    /// <summary>The main part as its head, its body's blocks and its tail — or null where it holds no body to spread.</summary>
    private static List<ContentNode>? Spread(ContentNode part, string name, StageMemory? memory)
    {
        var children = part.Children;
        var documentAt = -1;
        for (var at = 0; at < children.Count; at++)
            if (children[at] is DocxElement { Ignored: false } element && element.Is(DocxSpaces.W, "document"))
            {
                documentAt = at;
                break;
            }

        if (documentAt < 0) return null;

        var document = (DocxElement)children[documentAt];
        var inside = document.Children;
        var bodyAt = -1;
        for (var at = 0; at < inside.Count; at++)
            if (inside[at] is DocxElement { Ignored: false } element && element.Is(DocxSpaces.W, "body"))
            {
                bodyAt = at;
                break;
            }

        if (bodyAt < 0) return null;

        var body = (DocxElement)inside[bodyAt];
        var blocks = body.Children;

        // The body's own section, its end tag and whatever follows the last block are its tail; its start tag is its head's.
        var firstBlock = blocks.Count > 0 && blocks[0].Role == Roles.Open ? 1 : 0;
        var lastBlock = blocks.Count;
        if (lastBlock > firstBlock && blocks[lastBlock - 1].Role == Roles.Close) lastBlock--;

        var sectionAt = -1;
        for (var at = lastBlock - 1; at >= firstBlock; at--)
        {
            if (blocks[at] is DocxSectionElement) { sectionAt = at; break; }
            if (blocks[at] is DocxElement) break;
        }

        var tailFrom = sectionAt >= 0 ? sectionAt : lastBlock;

        var head = new List<ContentNode>();
        head.AddRange(children.Take(documentAt));
        head.AddRange(inside.Take(bodyAt));
        head.AddRange(blocks.Take(firstBlock));

        var tail = new List<ContentNode>();
        tail.AddRange(blocks.Skip(tailFrom));
        tail.AddRange(inside.Skip(bodyAt + 1));
        tail.AddRange(children.Skip(documentAt + 1));

        var spread = new List<ContentNode>(tailFrom - firstBlock + 2)
        {
            new DocxBodyHead(Gathered(head, part.Offset), name, document.Child(DocxSpaces.W, "background")),
        };

        for (var at = firstBlock; at < tailFrom; at++)
        {
            var block = blocks[at];
            spread.Add(block is DocxElement && !block.IsDerived ? Worked(block, memory) : block);
        }

        var section = sectionAt >= 0 ? ((DocxSectionElement)blocks[sectionAt]).Section : DocxSection.Usual;
        // The tail follows the body's last block, which follows the piece before it: its own section properties a block of the body too.
        spread.Add(new DocxBodyTail(Gathered(tail, null), section));

        return spread;
    }

    /// <summary>Pieces standing one after another, gathered into one piece standing where the first of them does.</summary>
    private static ContentNode Gathered(List<ContentNode> pieces, int? offset) =>
        ContentNode.Branch(DocxKinds.Element, pieces, Roles.Trivia, offset);

    /// <summary><paramref name="block"/> with everything worked out about it hung on it.</summary>
    private static ContentNode Worked(ContentNode block, StageMemory? memory)
    {
        // A block worked over as it was is the block it came to: what is hung on it is read from it alone.
        if (memory?.Recalled<ContentNode>(typeof(DocxBlocks), block) is { } kept) return kept;

        var made = Hung(block, memory);
        memory?.Keep(typeof(DocxBlocks), block, made);
        return made;
    }

    /// <summary>
    /// <paramref name="block"/> holding everything worked out about what is in it — each paragraph's, run's, table's, row's and cell's look — so a
    /// block worked out as it was is found the same. A block inside it counted from where it starts (a paragraph in a table's cell) is worked
    /// out once and found again where it is the same block, so an edit in one cell of a long table works out that cell's block alone.
    /// </summary>
    private static ContentNode Hung(ContentNode block, StageMemory? memory)
    {
        var facts = new List<object?>();
        Collected(block, facts, top: true, memory);
        return block.Holding(DocxKinds.Element, WorkedOut, new DocxWorkedOut(facts));
    }

    /// <summary>
    /// What <paramref name="node"/> and everything in it come to, in the order they are written, onto <paramref name="facts"/>. A block inside it counted
    /// from where it starts, and a table's row, is one fact of its own — what it and everything in it come to, compared by value — worked out once and
    /// kept by it, so a long table holds a fact for each row, and the rows no edit reached are the facts they were.
    /// </summary>
    private static void Collected(ContentNode node, List<object?> facts, bool top, StageMemory? memory)
    {
        if (!top && memory is not null && (node.IsOrigin || node is DocxRow))
        {
            if (memory.Recalled<DocxWorkedOut>(FactsKept, node) is not { } kept)
            {
                var own = new List<object?>();
                Collected(node, own, top: true, memory);
                memory.Keep(FactsKept, node, kept = new DocxWorkedOut(own));
            }

            facts.Add(kept);
            return;
        }

        switch (node)
        {
            case DocxParagraph paragraph:
                facts.Add(paragraph.Look);
                facts.Add(paragraph.Mark);
                facts.Add(paragraph.Label);
                facts.Add(paragraph.Section);
                break;
            case DocxRun run:
                facts.Add(run.Look);
                facts.Add(run.Field);
                break;
            case DocxTable table:
                facts.Add(table.Look);
                facts.Add(new DocxWorkedOut([.. table.Grid.Cast<object?>()]));
                break;
            case DocxRow row:
                facts.Add(row.Look);
                break;
            case DocxCell cell:
                facts.Add(cell.Look);
                facts.Add(cell.Table);
                facts.Add((cell.Column, cell.Span, cell.Down));
                break;
            case IDocxWorkedOut worked:
                facts.Add(worked.WorkedOut);
                break;
        }

        foreach (var child in node.Children) Collected(child, facts, top: false, memory);
    }

    /// <summary>What the document's memory keeps a block's or a row's facts under.</summary>
    private static readonly object FactsKept = new();
}

/// <summary>A node of the document's own that carries something worked out beyond its looks — a picture found, a field's result — compared by value.</summary>
internal interface IDocxWorkedOut
{
    object? WorkedOut { get; }
}
