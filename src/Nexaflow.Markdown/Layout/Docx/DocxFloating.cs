using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Where a drawing floating among the text is anchored on a page: the drawing, the top of the line holding its anchor and of the paragraph
/// that line is in, where across the page the anchor stands, and the column it stands in — all in the page's own device-independent pixels.
/// </summary>
internal sealed record DocxAnchorAt(ContentPart Part, DocxDrawing Drawing, double LineTop, double ParagraphTop, double AnchorX, double ColumnX,
                                    double ColumnWidth, string InPart);

/// <summary>
/// Places drawings floating among the text on their page, as Word places them (20.4.3): from the page, a margin, the column, the paragraph,
/// the line or the character their anchor names, aligned or offset as they say — and stacks them behind or in front of the text in the
/// order they say.
/// </summary>
internal static class DocxFloating
{
    /// <summary>Where on <paramref name="page"/> the drawing anchored at <paramref name="anchor"/> stands: its box, without its effects' room.</summary>
    public static LayoutRect Box(DocxPage page, DocxAnchorAt anchor)
    {
        var placement = anchor.Drawing.Placement;
        var section = page.Section;
        var width = DocxUnits.Dip(placement.Width);
        var height = DocxUnits.Dip(placement.Height);

        var left = DocxUnits.Dip(section.Start + section.Gutter);
        var right = page.Width - DocxUnits.Dip(section.End);
        var top = DocxUnits.Dip(section.Top);
        var bottom = page.Height - DocxUnits.Dip(section.Bottom);

        // Facing pages swap their inside and outside on even pages.
        var even = page.Number % 2 == 0;

        var (fromX, spanX) = placement.Horizontal?.From switch
        {
            "page" => (0, page.Width),
            "margin" => (left, right - left),
            "column" => (anchor.ColumnX, anchor.ColumnWidth),
            "character" => (anchor.AnchorX, 0),
            "leftMargin" => (0, left),
            "rightMargin" => (right, page.Width - right),
            "insideMargin" => even ? (right, page.Width - right) : (0, left),
            "outsideMargin" => even ? (0, left) : (right, page.Width - right),
            _ => (anchor.ColumnX, anchor.ColumnWidth),
        };

        var (fromY, spanY) = placement.Vertical?.From switch
        {
            "page" => (0, page.Height),
            "margin" => (top, bottom - top),
            "paragraph" => (anchor.ParagraphTop, 0),
            "line" => (anchor.LineTop, 0),
            "topMargin" => (0, top),
            "bottomMargin" => (bottom, page.Height - bottom),
            "insideMargin" => even ? (bottom, page.Height - bottom) : (0, top),
            "outsideMargin" => even ? (0, top) : (bottom, page.Height - bottom),
            _ => (anchor.ParagraphTop, 0),
        };

        var x = Along(placement.Horizontal, fromX, spanX, width, even);
        var y = Along(placement.Vertical, fromY, spanY, height, even);
        return new LayoutRect(x, y, width, height);
    }

    /// <summary>
    /// The drawings floating from <paramref name="page"/>'s header and footer, each where its anchor lands on the page — anchored in the margin's own
    /// lines, against the page's text width.
    /// </summary>
    public static List<DocxAnchorAt> InMargins(DocxPage page)
    {
        var anchors = new List<DocxAnchorAt>();
        var anchored = new List<(ContentPart Part, DocxDrawing Drawing, LayoutPoint Line, double X)>();
        foreach (var margin in (ReadOnlySpan<(LayoutTree Tree, LayoutPoint At)?>)[page.Header, page.Footer])
        {
            if (margin is not var (tree, at)) continue;

            anchored.Clear();
            Anchored(tree, at, anchored);
            foreach (var (part, drawing, line, x) in anchored)
                anchors.Add(new DocxAnchorAt(part, drawing, line.Y, line.Y, x, at.X, DocxUnits.Dip(page.Section.TextWidth), DocxParts.Holding(part) ?? string.Empty));
        }

        return anchors;
    }

    /// <summary>Where a drawing <paramref name="size"/> long stands from what it is placed against, from <paramref name="from"/> for <paramref name="span"/>.</summary>
    private static double Along(DrawingPosition? position, double from, double span, double size, bool even)
    {
        if (position is null) return from;

        if (position.Align is { Length: > 0 } align)
            return align switch
            {
                "center" => from + ((span - size) / 2),
                "right" or "bottom" => from + span - size,
                "inside" => even ? from + span - size : from,
                "outside" => even ? from : from + span - size,
                _ => from,
            };

        if (position.Percent is { } share) return from + (span * share);

        return from + DocxUnits.Dip(position.Offset);
    }

    /// <summary>
    /// Every drawing anchored in a line <paramref name="tree"/> holds, through every tree it puts down, with where the line it is in stands —
    /// <paramref name="at"/> being where <paramref name="tree"/> itself is put down — onto <paramref name="into"/>. A tree holding no anchor, through
    /// whatever it puts down, is passed over once that is known of it, so a table of rows holding none costs a look at each row.
    /// </summary>
    public static void Anchored(LayoutTree tree, LayoutPoint at, List<(ContentPart Part, DocxDrawing Drawing, LayoutPoint Line, double X)> into)
    {
        if (!HoldsAnchors(tree)) return;
        Anchored(tree, at, into, []);
    }

    /// <summary>The same, of the tree <paramref name="mount"/> puts down — each part said as it stands now through the mount, a row laid from a reading before.</summary>
    public static void Anchored(LayoutMount mount, LayoutPoint at, List<(ContentPart Part, DocxDrawing Drawing, LayoutPoint Line, double X)> into)
    {
        if (!HoldsAnchors(mount.Tree)) return;
        Anchored(mount.Tree, at, into, [mount]);
    }

    /// <summary>
    /// The same, each part a piece names said as it stands now through every mount walked through on the way down (<paramref name="through"/>),
    /// innermost first, as a piece's part is (<see cref="LayoutPiece.Part"/>) — so a drawing in a block put down again lazily is anchored where its
    /// part stands now, not where it stood when the block was laid — said only for a piece anchoring a drawing.
    /// </summary>
    private static void Anchored(LayoutTree tree, LayoutPoint at, List<(ContentPart Part, DocxDrawing Drawing, LayoutPoint Line, double X)> into,
                                 List<LayoutMount> through)
    {
        for (var piece = 0; piece < tree.Count; piece++)
        {
            if (tree.MountOf(piece) is { } mount)
            {
                if (!HoldsAnchors(mount.Tree)) continue;

                through.Add(mount);
                Anchored(mount.Tree, Origin(tree, piece, at), into, through);
                through.RemoveAt(through.Count - 1);
                continue;
            }

            if (tree.KindOf(piece) == DocxPieceKinds.Anchor && Restated(tree.PartOf(piece), through)?.TreePart() is { Node: DocxDrawing drawing } part)
                into.Add((part, drawing, Origin(tree, 0, at), Origin(tree, piece, at).X));
        }
    }

    /// <summary><paramref name="part"/> said as it stands now, through each mount of <paramref name="through"/>, innermost first.</summary>
    private static ISourcePart? Restated(ISourcePart? part, List<LayoutMount> through)
    {
        for (var at = through.Count - 1; at >= 0 && part is not null; at--) part = through[at].Restated(part);
        return part;
    }

    /// <summary>
    /// Whether <paramref name="tree"/> anchors a drawing anywhere, through every tree it puts down — worked out once for a tree, which never changes,
    /// and kept with it for as long as it lives.
    /// </summary>
    internal static bool HoldsAnchors(LayoutTree tree)
    {
        if (Anchoring.TryGetValue(tree, out var known)) return ReferenceEquals(known, Anchors);

        var holds = false;
        for (var piece = 0; piece < tree.Count && !holds; piece++)
            holds = tree.MountOf(piece) is { } mount ? HoldsAnchors(mount.Tree) : tree.KindOf(piece) == DocxPieceKinds.Anchor;

        Anchoring.AddOrUpdate(tree, holds ? Anchors : NoAnchors);
        return holds;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayoutTree, object> Anchoring = new();
    private static readonly object Anchors = new();
    private static readonly object NoAnchors = new();

    /// <summary>Where piece <paramref name="piece"/> of <paramref name="tree"/> stands, the tree put down at <paramref name="at"/>.</summary>
    private static LayoutPoint Origin(LayoutTree tree, int piece, LayoutPoint at)
    {
        var (x, y) = (at.X, at.Y);
        for (var up = piece; up >= 0; up = tree.Piece(up).Parent)
        {
            x += tree.Piece(up).Offset.X;
            y += tree.Piece(up).Offset.Y;
        }

        return new LayoutPoint(x, y);
    }
}
