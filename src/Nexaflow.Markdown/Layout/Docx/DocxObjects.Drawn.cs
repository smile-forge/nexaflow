using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Layout.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx;

internal sealed partial class DocxObjects
{
    /// <summary>
    /// A drawing standing on a line as a character does, as big as it says it is with its effects' room round it; or, for one floating among
    /// the text, a mark where it is anchored, for the page that line lands on to place it (<see cref="DocxAnchorInline"/>).
    /// </summary>
    private partial DocxInline? Drawn(ContentPart part, DocxElement element, DocxRunLook? look, string inPart)
    {
        if (element is not DocxDrawing { Graphic: not null } drawing || drawing.Placement.Hidden) return null;

        var placement = drawing.Placement;
        var run = look ?? new DocxRunLook();
        if (!placement.Inline) return new DocxAnchorInline(part, run);

        var (left, top, right, bottom) = placement.EffectExtent;
        var width = DocxUnits.Dip(placement.Width + left + right);
        var height = DocxUnits.Dip(placement.Height + top + bottom);

        return new DocxObjectInline(part, run, width, height, (build, at) =>
        {
            var box = new LayoutRect(at.X + DocxUnits.Dip(left), at.Y + DocxUnits.Dip(top), DocxUnits.Dip(placement.Width), DocxUnits.Dip(placement.Height));
            return Placed(build, part, drawing, box, inPart);
        });
    }

    /// <summary>
    /// Lays <paramref name="drawing"/> — <paramref name="part"/> — into <paramref name="box"/>: a piece standing for the drawing, so a press
    /// on it picks the drawing out, holding what it draws.
    /// </summary>
    public int Placed(LayoutBuilder build, ContentPart part, DocxDrawing drawing, LayoutRect box, string inPart)
    {
        var canvas = new DrawingCanvas(types.Medium, types.Facts.Theme, drawing.Pictures, (story, width) => StoryOf(part, story, inPart, width));

        var piece = build.Open(DocxPieceKinds.Drawing, part, box.TopLeft, LayoutStops.Both);
        build.Occupies(types.Medium.Rectangle(new LayoutRect(0, 0, box.Width, box.Height)));

        var inside = new LayoutRect(0, 0, box.Width, box.Height);
        switch (drawing.Graphic)
        {
            case DrawingChart chart:
                Charted(build, part, chart, inside, canvas, inPart);
                break;

            case DrawingDiagram diagram:
                Diagrammed(build, part, diagram, inside, canvas, inPart);
                break;

            case { } graphic:
                DrawingPainter.Paint(build, graphic, inside, canvas);
                break;
        }

        build.Covers(new LayoutRect(0, 0, box.Width, box.Height));
        build.Close();
        return piece;
    }

    /// <summary>A chart (<c>c:chartSpace</c>), drawn from the data its part holds, filling <paramref name="box"/>.</summary>
    partial void Charted(LayoutBuilder build, ContentPart part, DrawingChart chart, LayoutRect box, DrawingCanvas canvas, string inPart);

    /// <summary>A diagram — SmartArt — laid out from its data by its layout definition, filling <paramref name="box"/>.</summary>
    partial void Diagrammed(LayoutBuilder build, ContentPart part, DrawingDiagram diagram, LayoutRect box, DrawingCanvas canvas, string inPart);

    /// <summary>A text box's story — the part of <paramref name="drawing"/> its model names — laid at <paramref name="width"/>.</summary>
    private (LayoutTree Tree, double Height)? StoryOf(ContentPart drawing, ContentNode story, string inPart, double width)
    {
        foreach (var part in drawing.SelfAndDescendants())
            if (ReferenceEquals(part.Node, story)) return stories(part, inPart, width);

        return null;
    }
}

/// <summary>Where a drawing floating among the text is anchored: placed by the page the line holding it lands on.</summary>
internal sealed record DocxAnchorInline(ContentPart Part, DocxRunLook Look) : DocxInline(Part, Look);
