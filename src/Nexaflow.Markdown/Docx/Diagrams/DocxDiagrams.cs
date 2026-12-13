using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx.Diagrams;

/// <summary>A diagram's data part read (<c>dgm:dataModel</c>): the element, carrying its data model.</summary>
internal sealed class DocxDiagramData : DocxElement
{
    public DocxDiagramData(DocxElement element, SmartArtData data) : base(element) => Data = data;

    public SmartArtData Data { get; }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxDiagramData(new DocxElement(shape, Space, Local, Attributes, Ignored), Data);
}

/// <summary>A diagram's layout part read (<c>dgm:layoutDef</c>): the element, carrying its layout definition.</summary>
internal sealed class DocxDiagramLayout : DocxElement
{
    public DocxDiagramLayout(DocxElement element, SmartArtLayoutDefinition definition) : base(element) => Definition = definition;

    public SmartArtLayoutDefinition Definition { get; }

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxDiagramLayout(new DocxElement(shape, Space, Local, Attributes, Ignored), Definition);
}

/// <summary>A diagram's quick style part read (<c>dgm:styleDef</c>): the element, carrying the style each label takes.</summary>
internal sealed class DocxDiagramStyle : DocxElement
{
    public DocxDiagramStyle(DocxElement element, SmartArtQuickStyle style) : base(element) => Style = style;

    public SmartArtQuickStyle Style { get; }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxDiagramStyle(new DocxElement(shape, Space, Local, Attributes, Ignored), Style);
}

/// <summary>A diagram's colours part read (<c>dgm:colorsDef</c>): the element, carrying the colours each label gives.</summary>
internal sealed class DocxDiagramColors : DocxElement
{
    public DocxDiagramColors(DocxElement element, SmartArtColors colors) : base(element) => Colors = colors;

    public SmartArtColors Colors { get; }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxDiagramColors(new DocxElement(shape, Space, Local, Attributes, Ignored), Colors);
}

/// <summary>
/// A diagram as worked out from its four parts (21.4): the presentation tree its layout definition makes of its data — null where either part
/// is missing or says nothing to make one from — the quick style and colours its shapes are drawn in, its data, and the part its data is in,
/// where the text its shapes show is written.
/// </summary>
internal sealed record SmartArtDiagram(SmartArtPresentationNode? Presentation, SmartArtData? Data, SmartArtQuickStyle Style, SmartArtColors Colors,
                                       string? DataPart);

/// <summary>
/// What a drawing of a diagram draws, hung under the drawing it is drawn by (<c>w:drawing</c>): the diagram worked out — and the roots of its parts
/// as read, so a block holding the drawing is the same block only while its diagram's parts are the parts they were: a part read as it was is the
/// same node (§2 of the content pipeline), and one written in is another.
/// </summary>
internal sealed class DocxDiagramUse : ContentNode, IDocxWorkedOut
{
    public DocxDiagramUse(ContentNode shape, SmartArtDiagram diagram, DiagramParts written) : base(shape)
    {
        Diagram = diagram;
        Written = written;
    }

    public SmartArtDiagram Diagram { get; }

    /// <summary>The roots of the diagram's data, layout, quick style and colours parts, as read.</summary>
    public DiagramParts Written { get; }

    public object WorkedOut => Written;

    protected override ContentNode Reshaped(ContentNode shape) => new DocxDiagramUse(shape, Diagram, Written);

    /// <summary>The roots of a diagram's four parts, each the node it was read as — compared as those nodes.</summary>
    internal sealed record DiagramParts(DocxElement? Data, DocxElement? Layout, DocxElement? Style, DocxElement? Colors);
}

/// <summary>
/// Every diagram — SmartArt — a document draws (21.4), worked out: each of its parts' roots made a node of the language's own carrying what it
/// says — the data model (<see cref="DocxDiagramData"/>), the layout definition (<see cref="DocxDiagramLayout"/>), the quick style
/// (<see cref="DocxDiagramStyle"/>) and the colours (<see cref="DocxDiagramColors"/>) — and under each drawing of one, the presentation tree its
/// layout definition makes of its data (<see cref="DocxDiagramUse"/>): the facts true wherever the diagram is drawn. Where its shapes go is the
/// builder's, for that depends on the room and on measuring text.
///
/// <para>
/// What it makes it keeps (<see cref="StageMemory"/>): a diagram part read as it was keeps the root it was read into, and a part, or a block,
/// whose diagrams are drawn from the parts they were keeps what it came to — so a keystroke outside a diagram works nothing out again.
/// </para>
/// </summary>
internal sealed class DocxDiagrams(StageMemory? memory = null) : IAstStage
{
    public static DocxDiagrams Instance { get; } = new();

    /// <summary>The role a drawing's worked-out diagram is hung under.</summary>
    public const string Diagram = "docx-diagram";

    public string Name => "docx:diagrams";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        // Each diagram part's root made the language's own, by what it is — kept for the part while it is the part it was.
        var parts = document.Children;
        ContentNode[]? made = null;
        var roots = new Dictionary<string, DocxElement>(StringComparer.OrdinalIgnoreCase);
        for (var at = 0; at < parts.Count; at++)
        {
            if (DocxParts.NameOf(parts[at]) is not { } name || !IsDiagramPart(parts[at])) continue;

            var part = parts[at];
            var typed = DocxKeeping.Part(memory, typeof(DocxDiagrams), part, null, () => Typed(part));
            roots[name] = DocxParts.Root(typed)!;
            if (ReferenceEquals(typed, part)) continue;

            made ??= [.. parts];
            made[at] = typed;
        }

        if (roots.Count == 0) return tree;
        made ??= [.. parts];

        // Each drawing of a diagram given what its parts come to — a part, or a block, whose diagrams are drawn from the parts they were kept as
        // it came to.
        var drawnFrom = DocxKeptEntries.Of(roots.Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value)));
        var diagrams = new Dictionary<DrawingDiagram, DocxDiagramUse>();
        for (var at = 0; at < made.Length; at++)
        {
            if (made[at].Kind != DocxKinds.Part || DocxParts.NameOf(made[at]) is not { } name || roots.ContainsKey(name)) continue;

            var part = made[at];
            made[at] = DocxKeeping.Part(memory, typeof(DocxDiagrams), part, drawnFrom,
                () => AstRewrite.Each(part, node => this.Used(node, roots, diagrams),
                    block => DocxKeeping.Recalled(memory, typeof(DocxDiagrams), block, drawnFrom),
                    (block, carried) => DocxKeeping.Keep(memory, typeof(DocxDiagrams), block, drawnFrom, carried)));
        }

        return document.With(made);
    }

    /// <summary>
    /// The document with its diagrams' parts read and every drawing of a diagram given what they come to, told what changed in it since the document
    /// read last: a diagram part the change reached read again, a part holding drawings followed down to the blocks it reached, and every other as it
    /// was — while the facts are the ones they were and every diagram part comes to the very root it came to.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxDiagrams), tree, change, this.Run, (was, made) =>
        {
            if (was is not DocxDocument before || !ReferenceEquals(before.Facts, document.Facts)) return null;

            // A diagram's part written in is read again, not changed only where the change says: what draws it follows nothing.
            var typed = SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (_, part, _, _, within) =>
                !IsDiagramPart(part) ? part : within is null ? DocxKeeping.Part(memory, typeof(DocxDiagrams), part, null, () => Typed(part)) : null);
            if (typed is null) return null;

            var roots = RootsIn(document.Children, typed);
            if (roots.Count == 0) return ReferenceEquals(made, was) ? new StagedTree(tree, change.From(made)) : null;

            var drawnFrom = DocxKeptEntries.Of(roots.Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value)));
            if (!drawnFrom.Equals(DocxKeptEntries.Of(RootsIn(was.Children, made.Children).Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value))))) return null;

            var diagrams = new Dictionary<DrawingDiagram, DocxDiagramUse>();
            var parts = SyntaxChange.Followed(document.Children, was.Children, made.Children, change.Children, (at, part, stood, _, within) =>
            {
                if (part.Kind != DocxKinds.Part || DocxParts.NameOf(part) is not { } name || roots.ContainsKey(name)) return typed[at];

                return DocxKeeping.Followed(memory, typeof(DocxDiagrams), part, stood, within, drawnFrom,
                    used => AstRewrite.Each(part, stood!, used, within!, node => this.Used(node, roots, diagrams),
                        block => DocxKeeping.Recalled(memory, typeof(DocxDiagrams), block, drawnFrom),
                        (block, made) => DocxKeeping.Keep(memory, typeof(DocxDiagrams), block, drawnFrom, made)),
                    () => AstRewrite.Each(part, node => this.Used(node, roots, diagrams),
                        block => DocxKeeping.Recalled(memory, typeof(DocxDiagrams), block, drawnFrom),
                        (block, made) => DocxKeeping.Keep(memory, typeof(DocxDiagrams), block, drawnFrom, made)));
            });

            return parts is null ? null : new StagedTree(document.With(parts), change.From(made));
        });
    }

    /// <summary>The root each diagram part among <paramref name="parts"/> came to in <paramref name="typed"/>, by the part's name.</summary>
    private static Dictionary<string, DocxElement> RootsIn(IReadOnlyList<ContentNode> parts, IReadOnlyList<ContentNode> typed)
    {
        var roots = new Dictionary<string, DocxElement>(StringComparer.OrdinalIgnoreCase);
        for (var at = 0; at < parts.Count; at++)
            if (IsDiagramPart(parts[at]) && DocxParts.NameOf(parts[at]) is { } name && DocxParts.Root(typed[at]) is { } root) roots[name] = root;

        return roots;
    }

    /// <summary>Whether <paramref name="part"/>'s root is one of a diagram's four, read or not.</summary>
    private static bool IsDiagramPart(ContentNode part) =>
        DocxParts.Root(part) is DocxElement { Ignored: false, Space: DocxSpaces.Dgm, Local: "dataModel" or "layoutDef" or "styleDef" or "colorsDef" };

    /// <summary><paramref name="part"/>, a diagram part, with its root made the node of the language's own it is — itself where it is one already.</summary>
    private static ContentNode Typed(ContentNode part)
    {
        var children = part.Children;
        for (var at = 0; at < children.Count; at++)
        {
            if (children[at] is not DocxElement { Ignored: false } root) continue;
            if (root is DocxDiagramData or DocxDiagramLayout or DocxDiagramStyle or DocxDiagramColors) return part;

            DocxElement typed = root.Local switch
            {
                "dataModel" => new DocxDiagramData(root, SmartArtData.Of(root)),
                "layoutDef" => new DocxDiagramLayout(root, SmartArtLayoutDefinition.Of(root)),
                "styleDef" => new DocxDiagramStyle(root, SmartArtQuickStyle.Of(root)),
                _ => new DocxDiagramColors(root, SmartArtColors.Of(root)),
            };

            ContentNode[] rebuilt = [.. children];
            rebuilt[at] = typed;
            return part.With(rebuilt);
        }

        return part;
    }

    /// <summary><paramref name="node"/> carrying the diagram it draws, where it is a drawing of a diagram carrying none yet.</summary>
    private ContentNode Used(ContentNode node, Dictionary<string, DocxElement> roots, Dictionary<DrawingDiagram, DocxDiagramUse> diagrams) =>
        node is DocxDrawing { Graphic: DrawingDiagram graphic } drawing && !Carries(drawing) ? drawing.With([.. drawing.Children, this.Use(graphic, roots, diagrams)]) : node;

    private static bool Carries(DocxDrawing drawing)
    {
        foreach (var child in drawing.Children)
            if (child is DocxDiagramUse) return true;

        return false;
    }

    /// <summary>
    /// What hangs under a drawing of <paramref name="graphic"/>: the diagram its parts come to, worked out once for every drawing of it — and found again
    /// where its data part's root was worked out with the same layout, quick style and colours before, so a block written in beside a diagram
    /// presents nothing of it again.
    /// </summary>
    private DocxDiagramUse Use(DrawingDiagram graphic, Dictionary<string, DocxElement> roots, Dictionary<DrawingDiagram, DocxDiagramUse> diagrams)
    {
        if (diagrams.TryGetValue(graphic, out var used)) return used;

        DocxElement? Root(string? name) => name is not null && roots.TryGetValue(name, out var root) ? root : null;

        var parts = new DocxDiagramUse.DiagramParts(Root(graphic.Data), Root(graphic.Layout), Root(graphic.Style), Root(graphic.Colors));
        var diagram = parts.Data is { } keyed && memory?.Recalled<DiagramAs>(typeof(DocxDiagrams), keyed) is { } kept && kept.Parts == parts && kept.Part == graphic.Data
            ? kept.Diagram
            : this.Diagrammed(graphic, parts);

        var holding = ContentNode.Branch(DocxKinds.Element, [ContentNode.Holding(DocxKinds.Element, Diagram, diagram)], Roles.Derived);
        used = new DocxDiagramUse(holding, diagram, parts);
        diagrams[graphic] = used;
        return used;
    }

    /// <summary>The diagram <paramref name="parts"/> come to, worked out — and kept by its data part's root, with what else it was worked out from.</summary>
    private SmartArtDiagram Diagrammed(DrawingDiagram graphic, DocxDiagramUse.DiagramParts parts)
    {
        var data = (parts.Data as DocxDiagramData)?.Data;
        var definition = (parts.Layout as DocxDiagramLayout)?.Definition;
        var presentation = data is not null && definition is not null ? SmartArtPresenting.Present(data, definition) : null;

        var diagram = new SmartArtDiagram(presentation, data, (parts.Style as DocxDiagramStyle)?.Style ?? SmartArtQuickStyle.Usual,
                                          (parts.Colors as DocxDiagramColors)?.Colors ?? SmartArtColors.Usual, graphic.Data);
        if (parts.Data is { } keyed) memory?.Keep(typeof(DocxDiagrams), keyed, new DiagramAs(parts, graphic.Data, diagram));
        return diagram;
    }

    /// <summary>A diagram worked out, with the roots of the parts and the data part's name it was worked out from.</summary>
    private sealed record DiagramAs(DocxDiagramUse.DiagramParts Parts, string? Part, SmartArtDiagram Diagram);
}
