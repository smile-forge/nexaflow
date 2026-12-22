using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Paragraphs set in a frame (<c>w:framePr</c>) as laid on a page: the frame's box, each of their lines and the paragraph it is of — by its index
/// among them — where it stands on the page, what the frame keeps the text round it off, and the look its paragraphs draw round it.
/// </summary>
internal sealed record DocxFramed(LayoutRect Box, List<(LayoutMount Line, int Paragraph, LayoutPoint At)> Lines, DocxKeepOff? KeepOff, DocxParagraphLook Look);

/// <summary>
/// Lays paragraphs set in a frame as Word does (17.3.1.11): set apart from the text round them, in a box as wide as the frame says or as its words
/// come to, as tall as it says or they come to, placed against the page, its margins or the column — or, anchored to the text, where the paragraph
/// after them stands — aligned or offset as it says; the text round it kept off beside it or above and below it, the space it says either side. A
/// drop cap is a frame too: its letter set beside the first lines of the paragraph after it, down as many lines as it says, or in the margin
/// before them.
/// </summary>
internal sealed class DocxFraming(DocxTypesetting types, DocxBlockLaying blocks)
{
    /// <summary>
    /// <paramref name="run"/>, paragraphs one after another framed alike as <paramref name="frame"/> says, of the part named <paramref name="inPart"/>,
    /// laid in their frame on <paramref name="page"/> — the column they stand in starting at <paramref name="column"/>, the text round them having come
    /// <paramref name="flowY"/> down the page — or null where one cannot be set, so they are set where they stand among the text.
    /// </summary>
    public DocxFramed? Framed(IReadOnlyList<ContentPart> run, DocxFrame frame, DocxPage page, (double X, double Width) column, double flowY, string inPart)
    {
        var (fromX, spanX) = Across(frame, page, column);
        // With no width of its own, as wide as its widest line set in the column's width — wherever the frame is placed against, as Word sets it.
        var width = frame.Width is double written and > 0 ? DocxUnits.Dip(written) : this.Widest(run, inPart, column.Width);
        if (width is not { } room) return null;

        if (this.Set(run, inPart, room) is not var (lines, content)) return null;

        var height = frame.SizedAs switch
        {
            "exact" when frame.Height is double exact and > 0 => DocxUnits.Dip(exact),
            "atLeast" when frame.Height is double least and > 0 => Math.Max(DocxUnits.Dip(least), content),
            _ => content,
        };

        var even = page.Number % 2 == 0;
        var x = Along(frame.XAlign, frame.X, fromX, spanX, room, even, "left", "center", "right");
        var (fromY, spanY) = Down(frame, page, flowY);
        // One set in line with the text stands where the text has come to, whatever offset it is given; against the text a frame is only ever offset, an
        // alignment saying nothing there.
        var y = frame.YAlign == "inline" ? flowY
              : frame.DownFrom == "text" ? flowY + DocxUnits.Dip(frame.Y ?? 0)
              : Along(frame.YAlign, frame.Y, fromY, spanY, height, even, "top", "center", "bottom");

        var box = new LayoutRect(x, y, room, height);
        var placed = new List<(LayoutMount Line, int Paragraph, LayoutPoint At)>(lines.Count);
        for (var at = 0; at < lines.Count; at++)
        {
            var (line, paragraph, top, place) = lines[at];
            var first = at == 0 || lines[at - 1].Paragraph != paragraph;
            var last = at + 1 == lines.Count || lines[at + 1].Paragraph != paragraph;
            var stood = (place with { Top = y + place.Top }).Stood(line.Tree, y + top, line.Tree.Piece(0).Box.Height, first, last);
            placed.Add((line, paragraph, new LayoutPoint(x, stood)));
        }

        var (across, down) = (DocxUnits.Dip(frame.HorizontalSpace ?? 0), DocxUnits.Dip(frame.VerticalSpace ?? 0));
        var wrap = frame.TextRound is "none" or "notBeside" ? "topAndBottom" : "square";
        var keepOff = new DocxKeepOff(box, wrap, "bothSides", (down, down, across, across), null);
        return new DocxFramed(box, placed, keepOff, Look(run[0]));
    }

    /// <summary>
    /// <paramref name="cap"/>, a drop cap's paragraph framed as <paramref name="frame"/> says, laid beside the first lines of the paragraph after it —
    /// standing <paramref name="top"/> down the page in the column at <paramref name="column"/>, its lines <paramref name="lineHeight"/> tall, the first's
    /// baseline <paramref name="baseline"/> down it: its letter's baseline on that of the last line it drops beside, and the text of those lines kept off
    /// it on its right. In the margin, it stands before them and keeps nothing off. Null where it cannot be set.
    /// </summary>
    public DocxFramed? Dropped(ContentPart cap, DocxFrame frame, (double X, double Width) column, double top, double lineHeight, double baseline, string inPart)
    {
        if (this.Widest([cap], inPart, column.Width) is not { } width || this.Set([cap], inPart, width) is not { Lines: { Count: > 0 } lines }) return null;

        var dropped = Math.Max(1, frame.DropLines ?? 1);
        var capBaseline = DocxBlockLaying.Baseline(lines[0].Line.Tree);
        var space = DocxUnits.Dip(frame.HorizontalSpace ?? 0);
        var x = frame.DropCap == "margin" ? column.X - width - space : column.X;
        var y = top + baseline + ((dropped - 1) * lineHeight) - capBaseline;

        var placed = new List<(LayoutMount Line, int Paragraph, LayoutPoint At)>(lines.Count);
        foreach (var (line, paragraph, lineTop, _) in lines) placed.Add((line, paragraph, new LayoutPoint(x, y + lineTop)));

        var box = new LayoutRect(x, top, width, dropped * lineHeight);
        var keepOff = frame.DropCap == "margin" ? null : new DocxKeepOff(box, "square", "right", (0, 0, 0, space), null);
        return new DocxFramed(box, placed, keepOff, Look(cap));
    }

    /// <summary>
    /// Draws what the frame's paragraphs draw round it — their shading, and their borders the space they say out from it — moved by <paramref name="by"/>
    /// from where it stands on its page to where it is drawn.
    /// </summary>
    public void Decorate(LayoutBuilder build, DocxFramed framed, LayoutPoint by)
    {
        var look = framed.Look;
        var space = (Top: Space(look.BorderTop), Bottom: Space(look.BorderBottom), Start: Space(look.BorderStart), End: Space(look.BorderEnd));
        var box = new LayoutRect(framed.Box.X + by.X - space.Start, framed.Box.Y + by.Y - space.Top, framed.Box.Width + space.Start + space.End,
                                 framed.Box.Height + space.Top + space.Bottom);

        if (DocxColours.Shaded(look.Shade, types.Facts.Theme, 0xFF000000) is { } fill) build.Draw(new WashMark(box, types.Ink(fill)));

        blocks.Border(build, look.BorderTop, new LayoutPoint(box.X, box.Y), new LayoutPoint(box.Right, box.Y));
        blocks.Border(build, look.BorderBottom, new LayoutPoint(box.X, box.Bottom), new LayoutPoint(box.Right, box.Bottom));
        blocks.Border(build, look.BorderStart, new LayoutPoint(box.X, box.Y), new LayoutPoint(box.X, box.Bottom));
        blocks.Border(build, look.BorderEnd, new LayoutPoint(box.Right, box.Y), new LayoutPoint(box.Right, box.Bottom));
    }

    /// <summary>Whether <paramref name="framed"/>'s paragraphs draw anything round it.</summary>
    public bool Decorated(DocxFramed framed) =>
        framed.Look.BorderTop is { IsNone: false } || framed.Look.BorderBottom is { IsNone: false } || framed.Look.BorderStart is { IsNone: false }
        || framed.Look.BorderEnd is { IsNone: false } || DocxColours.Shaded(framed.Look.Shade, types.Facts.Theme, 0xFF000000) is not null;

    /// <summary>
    /// How wide a frame saying nothing of its width comes to: as wide as the widest line its paragraphs come to set <paramref name="room"/> wide — their
    /// words with their indents — or null where one cannot be set.
    /// </summary>
    private double? Widest(IReadOnlyList<ContentPart> run, string inPart, double room)
    {
        var widest = 0.0;
        foreach (var part in run)
        {
            if (blocks.LinesAround(part, inPart, room, null, default) is not { } set || part.Node is not DocxParagraph paragraph) return null;

            var end = DocxUnits.Dip(paragraph.Look.End ?? 0);
            foreach (var reach in set.Reaches) widest = Math.Max(widest, reach + end);
        }

        return Math.Clamp(Math.Ceiling(widest), 1, Math.Max(room, 1));
    }

    /// <summary>
    /// <paramref name="run"/>'s paragraphs set <paramref name="width"/> wide one under another, with the space each says above and below it — each line,
    /// the paragraph it is of and where it stands down the frame — and how tall they come to; null where one cannot be set.
    /// </summary>
    private (List<(LayoutMount Line, int Paragraph, double Top, DocxParagraphPlace Place)> Lines, double Height)? Set(IReadOnlyList<ContentPart> run, string inPart, double width)
    {
        var lines = new List<(LayoutMount Line, int Paragraph, double Top, DocxParagraphPlace Place)>();
        var y = 0.0;
        for (var at = 0; at < run.Count; at++)
        {
            if (run[at].Node is not DocxParagraph paragraph || blocks.LinesAround(run[at], inPart, width, null, default) is not { } set) return null;

            var before = DocxPaging.Before(paragraph, at > 0 ? run[at - 1].Node as DocxParagraph : null, first: at == 0, types.Facts.Settings);
            var after = DocxPaging.After(paragraph, at + 1 < run.Count ? run[at + 1].Node as DocxParagraph : null);
            var place = new DocxParagraphPlace(y, before, after);
            y += before;
            foreach (var (line, top, _, _) in set.Lines) lines.Add((line, at, y + top, place));
            y += set.Lines.Sum(line => line.Height) + after;
        }

        return (lines, y);
    }

    /// <summary>Where across the page a frame is placed against, and how wide that is: the page, its margins, or the column the text stands in.</summary>
    private static (double From, double Span) Across(DocxFrame frame, DocxPage page, (double X, double Width) column)
    {
        var section = page.Section;
        var left = DocxUnits.Dip(section.Start + section.Gutter);
        return frame.AcrossFrom switch
        {
            "page" => (0, page.Width),
            "margin" => (left, page.Width - DocxUnits.Dip(section.End) - left),
            _ => column,
        };
    }

    /// <summary>Where down the page a frame is placed against, and how tall that is: the page, its margins, or where the text round it has come to.</summary>
    private static (double From, double Span) Down(DocxFrame frame, DocxPage page, double flowY)
    {
        var top = DocxUnits.Dip(page.Section.Top);
        return frame.DownFrom switch
        {
            "page" => (0, page.Height),
            "margin" => (top, page.Height - DocxUnits.Dip(page.Section.Bottom) - top),
            _ => (flowY, 0),
        };
    }

    /// <summary>
    /// Where a frame <paramref name="size"/> long stands from what it is placed against, from <paramref name="from"/> for <paramref name="span"/>: aligned
    /// as <paramref name="align"/> says — inside and outside swapping on facing even pages — else offset by <paramref name="offset"/>.
    /// </summary>
    private static double Along(string? align, double? offset, double from, double span, double size, bool even, string start, string middle, string end)
    {
        if (align is null) return from + DocxUnits.Dip(offset ?? 0);

        if (align == middle) return from + ((span - size) / 2);
        if (align == end || (align == "outside" && !even) || (align == "inside" && even)) return from + span - size;
        return from;
    }

    /// <summary>The look of <paramref name="paragraph"/>, the first of a frame's — what it draws round the frame.</summary>
    private static DocxParagraphLook Look(ContentPart paragraph) => (paragraph.Node as DocxParagraph)?.Look ?? new DocxParagraphLook();

    private static double Space(DocxBorder? border) => border is { IsNone: false } ? DocxUnits.Dip(border.Space + border.Width) : 0;

    /// <summary>What the frames a header or footer sets keep the page's text off, where it stands on the page — kept by the story's tree as laid.</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayoutTree, List<DocxKeepOff>> KeepOffs = new();

    /// <summary>What the frames a header's or footer's <paramref name="tree"/> sets keep the page's text off — nothing for one setting none.</summary>
    public static IReadOnlyList<DocxKeepOff> KeepOffsOf(LayoutTree tree) => KeepOffs.TryGetValue(tree, out var keptOff) ? keptOff : [];
}

