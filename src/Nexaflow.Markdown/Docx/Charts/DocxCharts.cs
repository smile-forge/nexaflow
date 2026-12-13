using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx.Charts;

/// <summary>What a chart is drawn from, compared by value: the part it is written in, and the characters of that part and of its style and colour parts.</summary>
internal sealed record DocxChartWritten(string Part, string Chart, string? Style, string? Colors);

/// <summary>
/// A chart part's root (<c>c:chartSpace</c>) as worked out: the chart it says (<see cref="DocxChart"/>), and what it is drawn from — so the
/// builder draws the chart from what was read of it, never from its characters.
/// </summary>
internal sealed class DocxChartSpace : DocxElement, IDocxWorkedOut
{
    public DocxChartSpace(DocxElement element, DocxChart chart, DocxChartWritten written) : base(element)
    {
        Chart = chart;
        Written = written;
    }

    public DocxChart Chart { get; }

    /// <summary>What the chart is drawn from.</summary>
    public DocxChartWritten Written { get; }

    public object WorkedOut => Written;

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxChartSpace(new DocxElement(shape, Space, Local, Attributes, Ignored), Chart, Written);
}

/// <summary>
/// Hung under a drawing of a chart (<see cref="DocxDrawing"/>): what the chart it draws is drawn from. The chart is written in a part of its
/// own, so the block holding the drawing is the same block only where its chart is the same chart as well.
/// </summary>
internal sealed class DocxChartDrawn : ContentNode, IDocxWorkedOut
{
    public DocxChartDrawn(ContentNode written, DocxChartWritten chart) : base(written) => Chart = chart;

    /// <summary>What the chart the drawing draws is drawn from.</summary>
    public DocxChartWritten Chart { get; }

    public object WorkedOut => Chart;

    protected override ContentNode Reshaped(ContentNode shape) => new DocxChartDrawn(shape, Chart);
}

/// <summary>
/// What each chart of a document says (21.2 DrawingML charts): every chart part's <c>c:chartSpace</c> read into a chart
/// (<see cref="DocxChart"/>, held by <see cref="DocxChartSpace"/> in its root's place), its style and colours taken from the parts its own
/// relationships lead to — and on every drawing of a chart, what that chart is drawn from (<see cref="DocxChartDrawn"/>).
/// </summary>
internal sealed class DocxCharts(StageMemory? memory = null) : IAstStage
{
    public static DocxCharts Instance { get; } = new();

    /// <summary>The role what a drawing's chart is drawn from is hung under.</summary>
    public const string Drawn = "docx-chart-drawn";

    /// <summary>The kind of relationship leading from a chart part to its style part.</summary>
    public const string StyleRelationship = "chartStyle";

    /// <summary>The kind of relationship leading from a chart part to its colour part.</summary>
    public const string ColorRelationship = "chartColorStyle";

    public string Name => "docx:charts";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var parts = document.Children;
        ContentNode[]? made = null;
        var charts = new Dictionary<string, DocxChartWritten>(StringComparer.OrdinalIgnoreCase);

        for (var at = 0; at < parts.Count; at++)
        {
            if (DocxParts.NameOf(parts[at]) is not { } name || Charted(document, parts[at], name) is not { } read) continue;

            made ??= [.. parts];
            made[at] = read.Part;
            charts[name] = read.Written;
        }

        if (made is null) return tree;

        // Every drawing of a chart carries what its chart is drawn from — a part, or a block, holding none the same as it was, and one whose
        // charts are drawn from what they were drawn from kept as it came to.
        var drawnFrom = DocxKeptEntries.Of(charts.Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value)));
        for (var at = 0; at < made.Length; at++)
        {
            if (made[at].Kind != DocxKinds.Part || DocxParts.Root(made[at]) is DocxChartSpace) continue;

            var part = made[at];
            made[at] = DocxKeeping.Part(memory, typeof(DocxCharts), part, drawnFrom,
                () => AstRewrite.Each(part, node => Carried(node, charts),
                    block => DocxKeeping.Recalled(memory, typeof(DocxCharts), block, drawnFrom),
                    (block, carried) => DocxKeeping.Keep(memory, typeof(DocxCharts), block, drawnFrom, carried)));
        }

        return document.With(made);
    }

    /// <summary>
    /// The document with its charts read and every drawing of one carrying what it is drawn from, told what changed in it since the document read
    /// last: a chart part the change reached read again, a part holding drawings followed down to the blocks it reached, and every other as it was
    /// — while the facts are the ones they were and every chart is written as it was.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxCharts), tree, change, this.Run, (was, made) =>
        {
            if (was is not DocxDocument before || !ReferenceEquals(before.Facts, document.Facts)) return null;

            // Every chart part as it was read where it is the part it was, and read again where the change reached it.
            // A chart written in is a chart read again, not one changed only where the change says: what draws it follows nothing.
            var typed = SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (_, part, _, _, within) =>
                DocxParts.NameOf(part) is { } name && Charted(document, part, name) is { } read ? within is null ? read.Part : null : part);
            if (typed is null) return null;

            var charts = ChartsIn(typed);
            if (charts.Count == 0) return ReferenceEquals(made, was) ? new StagedTree(tree, change.From(made)) : null;

            var drawnFrom = DocxKeptEntries.Of(charts.Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value)));
            if (!drawnFrom.Equals(DocxKeptEntries.Of(ChartsIn(made.Children).Select(pair => new KeyValuePair<string, object?>(pair.Key, pair.Value))))) return null;

            var parts = SyntaxChange.Followed(document.Children, was.Children, made.Children, change.Children, (at, part, stood, _, within) =>
            {
                if (typed[at].Kind != DocxKinds.Part || DocxParts.Root(typed[at]) is DocxChartSpace) return typed[at];

                return DocxKeeping.Followed(memory, typeof(DocxCharts), part, stood, within, drawnFrom,
                    carried => AstRewrite.Each(part, stood!, carried, within!, node => Carried(node, charts),
                        block => DocxKeeping.Recalled(memory, typeof(DocxCharts), block, drawnFrom),
                        (block, made) => DocxKeeping.Keep(memory, typeof(DocxCharts), block, drawnFrom, made)),
                    () => AstRewrite.Each(part, node => Carried(node, charts),
                        block => DocxKeeping.Recalled(memory, typeof(DocxCharts), block, drawnFrom),
                        (block, made) => DocxKeeping.Keep(memory, typeof(DocxCharts), block, drawnFrom, made)));
            });

            return parts is null ? null : new StagedTree(document.With(parts), change.From(made));
        });
    }

    /// <summary>What each chart among <paramref name="parts"/> was written as, by the part's name.</summary>
    private static Dictionary<string, DocxChartWritten> ChartsIn(IReadOnlyList<ContentNode> parts)
    {
        var charts = new Dictionary<string, DocxChartWritten>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts)
            if (DocxParts.Root(part) is DocxChartSpace space && DocxParts.NameOf(part) is { } name) charts[name] = space.Written;

        return charts;
    }

    /// <summary><paramref name="node"/> carrying what its chart is drawn from, where it is a drawing of one of <paramref name="charts"/> carrying nothing yet.</summary>
    private static ContentNode Carried(ContentNode node, Dictionary<string, DocxChartWritten> charts) =>
        node is DocxDrawing { Graphic: DrawingChart chart } drawing && charts.TryGetValue(chart.Part, out var written) && !Carries(drawing)
            ? drawing.With([.. drawing.Children, new DocxChartDrawn(ContentNode.Branch(DocxKinds.Element, [ContentNode.Holding(DocxKinds.Element, Drawn, written)], Roles.Derived), written)])
            : node;

    private static bool Carries(DocxDrawing drawing)
    {
        foreach (var child in drawing.Children)
            if (child is DocxChartDrawn) return true;

        return false;
    }

    /// <summary>The part <paramref name="part"/> named <paramref name="name"/> with its chart read, and what the chart is drawn from — or null for a part holding no chart.</summary>
    private static (ContentNode Part, DocxChartWritten Written)? Charted(DocxDocument document, ContentNode part, string name)
    {
        var children = part.Children;
        var rootAt = -1;
        for (var at = 0; at < children.Count; at++)
            if (children[at] is DocxElement { Ignored: false } element)
            {
                rootAt = element.Is(DocxSpaces.C, "chartSpace") && element is not DocxChartSpace ? at : -1;
                break;
            }

        if (rootAt < 0) return null;

        var relationships = document.Facts.RelationshipsOf(name);
        var style = Related(document, relationships, StyleRelationship);
        var colors = Related(document, relationships, ColorRelationship);

        var root = (DocxElement)children[rootAt];
        var chart = ChartReading.Of(root, DocxParts.Root(style), DocxParts.Root(colors), document.Facts.Theme);
        var written = new DocxChartWritten(name, part.Print(), style?.Print(), colors?.Print());

        ContentNode[] rebuilt = [.. children];
        rebuilt[rootAt] = new DocxChartSpace(root, chart, written);
        return (part.With(rebuilt), written);
    }

    /// <summary>The part a relationship of <paramref name="kind"/> among <paramref name="relationships"/> leads to, or null.</summary>
    private static ContentNode? Related(DocxDocument document, DocxRelationships relationships, string kind)
    {
        foreach (var relationship in relationships.All)
            if (!relationship.External && relationship.Kind == kind) return DocxParts.Find(document, relationship.Target);

        return null;
    }
}
