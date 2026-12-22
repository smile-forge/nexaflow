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
        if (PlacesOf(part) is not { } at) return null;

        var body = Body(part, at);
        var spread = new List<ContentNode>(at.Tail - at.First + 2) { HeadOf(part, at, name) };

        for (var block = at.First; block < at.Tail; block++) spread.Add(Block(body.Children[block], memory));

        spread.Add(TailOf(part, at));
        return spread;
    }

    /// <summary>A piece of a body standing among its blocks, with everything worked out about it hung on it where it is an element of the body's own.</summary>
    private static ContentNode Block(ContentNode block, StageMemory? memory) => block is DocxElement && !block.IsDerived ? Worked(block, memory) : block;

    /// <summary>
    /// Where the main part's body stands, and its blocks: its document among the part's children, its body among the document's, the first of the
    /// body's blocks — after its start tag — the first piece of its tail — its own section, its end tag, whatever follows the last block — and that
    /// section where it has one, or -1.
    /// </summary>
    private readonly record struct BodyPlaces(int Document, int Body, int First, int Tail, int Section);

    /// <summary>Where <paramref name="part"/>'s body and its blocks stand, or null where it holds no body.</summary>
    private static BodyPlaces? PlacesOf(ContentNode part)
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

        var inside = children[documentAt].Children;
        var bodyAt = -1;
        for (var at = 0; at < inside.Count; at++)
            if (inside[at] is DocxElement { Ignored: false } element && element.Is(DocxSpaces.W, "body"))
            {
                bodyAt = at;
                break;
            }

        if (bodyAt < 0) return null;

        var blocks = inside[bodyAt].Children;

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

        return new BodyPlaces(documentAt, bodyAt, firstBlock, sectionAt >= 0 ? sectionAt : lastBlock, sectionAt);
    }

    /// <summary>The body of <paramref name="part"/>, standing where <paramref name="at"/> says.</summary>
    private static ContentNode Body(ContentNode part, BodyPlaces at) => part.Children[at.Document].Children[at.Body];

    /// <summary>What stands before the body's first block — the part's line, the document's start, the body's start tag — gathered as the body's head.</summary>
    private static DocxBodyHead HeadOf(ContentNode part, BodyPlaces at, string name)
    {
        var document = (DocxElement)part.Children[at.Document];
        var head = new List<ContentNode>();
        head.AddRange(part.Children.Take(at.Document));
        head.AddRange(document.Children.Take(at.Body));
        head.AddRange(Body(part, at).Children.Take(at.First));

        return new DocxBodyHead(Gathered(head, part.Offset), name, document.Child(DocxSpaces.W, "background"));
    }

    /// <summary>What follows the body's last block — its own section, its end tag, the document's end — gathered as the body's tail.</summary>
    private static DocxBodyTail TailOf(ContentNode part, BodyPlaces at)
    {
        var inside = part.Children[at.Document].Children;
        var blocks = Body(part, at).Children;

        var tail = new List<ContentNode>();
        tail.AddRange(blocks.Skip(at.Tail));
        tail.AddRange(inside.Skip(at.Body + 1));
        tail.AddRange(part.Children.Skip(at.Document + 1));

        var section = at.Section >= 0 ? ((DocxSectionElement)blocks[at.Section]).Section : DocxSection.Usual;
        // The tail follows the body's last block, which follows the piece before it: its own section properties a block of the body too.
        return new DocxBodyTail(Gathered(tail, null), section);
    }

    /// <summary>Where the main part stands among <paramref name="document"/>'s parts, or -1.</summary>
    private static int MainAt(DocxDocument document)
    {
        for (var at = 0; at < document.Children.Count; at++)
            if (DocxParts.NameOf(document.Children[at]) is { } name && string.Equals(name, document.Facts.Main, StringComparison.OrdinalIgnoreCase)) return at;

        return -1;
    }

    /// <summary>
    /// The document with its main part spread, told what changed in it since the document spread last: each block of the body the change reached
    /// worked out again where it stands among the spread, the tail gathered again behind the blocks, and everything else as it was — and the change
    /// told where those stand now. Null where the change reaches the main part anywhere but among its body's blocks, or changes how many parts there are.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxBlocks), tree, change, this.Run, (was, made) => was is DocxDocument before ? this.Followed(document, before, made, change!) : null);
    }

    private StagedTree? Followed(DocxDocument document, DocxDocument was, ContentNode made, SyntaxChange change)
    {
        var main = MainAt(document);
        if (main < 0 || MainAt(was) != main) return null;

        IReadOnlyList<ChildChange>? inMain = null;
        foreach (var reached in change.Children)
        {
            if (reached.At == main && reached.Within is { } within) inMain = within;
            else if (reached.Removed != reached.Inserted || (reached.At <= main && main < reached.At + reached.Inserted)) return null;
        }

        var part = document.Children[main];
        var stood = was.Children[main];
        if (PlacesOf(part) is not { } now || PlacesOf(stood) is not { } then || now.Document != then.Document || now.Body != then.Body || now.First != then.First) return null;

        var blocksNow = now.Tail - now.First;
        var blocksThen = then.Tail - then.First;
        if (made.Children.Count != was.Children.Count + blocksThen + 1 || made.Children[main] is not DocxBodyHead) return null;

        // Within the main part, the change reaches only its document, and in that only its body, and in that only its blocks.
        var inBody = inMain is null ? [] : Into(Into(inMain, now.Document), now.Body);
        if (inBody is null) return null;

        var shifted = new List<ChildChange>(inBody.Count);
        foreach (var reached in inBody)
        {
            if (reached.At < now.First || reached.At + reached.Inserted > now.Tail) return null;
            shifted.Add(reached with { At = reached.At - now.First });
        }

        if (SyntaxChange.Followed(Body(part, now).Children.Slice(now.First, blocksNow),
                                  Body(stood, then).Children.Slice(then.First, blocksThen),
                                  made.Children.Slice(main + 1, blocksThen),
                                  shifted, (_, block, _, _, _) => Block(block, memory)) is not { } blocks) return null;

        // The spread joined from its pieces, every run of the blocks the change did not reach the run the spread before held.
        var parts = document.Children.Slice(0, main)
            .Concat([made.Children[main]])
            .Concat(blocks)
            .Concat([TailOf(part, now)])
            .Concat(document.Children.Slice(main + 1, document.Children.Count - main - 1));

        // The change told where everything stands now: the blocks among the spread, the tail gathered again, the parts after it moved along.
        var told = new List<ChildChange>();
        foreach (var reached in change.Children)
            if (reached.At < main) told.Add(reached);

        foreach (var reached in shifted) told.Add(reached with { At = reached.At + main + 1 });
        told.Add(ChildChange.Spliced(main + 1 + blocksNow, 1, 1));

        foreach (var reached in change.Children)
            if (reached.At > main) told.Add(reached with { At = reached.At + blocksNow + 1 });

        return new StagedTree(document.With(parts), new SyntaxChange(made, told));
    }

    /// <summary>What changed within the child at <paramref name="at"/>, where that is all <paramref name="changes"/> say changed — else null.</summary>
    private static IReadOnlyList<ChildChange>? Into(IReadOnlyList<ChildChange>? changes, int at) =>
        changes is [{ Within: { } within } only] && only.At == at ? within : null;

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
                facts.Add((row.Rule, row.Under));
                break;
            case DocxCell cell:
                facts.Add(cell.Look);
                facts.Add(cell.Table);
                facts.Add((cell.Column, cell.Span, cell.Down));
                facts.Add(cell.Edges);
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
