using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Diagrams;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Layout.Docx.Diagrams;
using Nexaflow.Markdown.Layout.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx;

internal sealed partial class DocxObjects
{
    /// <summary>
    /// A diagram — SmartArt — laid out from its data by its layout definition (21.4): the presentation tree its stage made of it, hung under the
    /// drawing (<see cref="DocxDiagramUse"/>), laid in the drawing's box — its shapes placed, its text fitted — and painted, its text set from
    /// the data part it is written in, so a caret stands in it.
    /// </summary>
    private void Diagrammed(LayoutBuilder build, ContentPart part, LayoutRect box, DrawingCanvas canvas)
    {
        if (part.Node.Children.OfType<DocxDiagramUse>().FirstOrDefault()?.Diagram is not { Presentation: { } presentation, Data: { } data } worked) return;

        var painting = new SmartArtPainting(worked, canvas, Types, DocxParts.Named(Builder.Document, worked.DataPart));
        var laid = new SmartArtLayingOut(presentation, data, painting).Lay(box.Width / DocxUnits.PerPoint, box.Height / DocxUnits.PerPoint);
        painting.Paint(build, laid, box);
    }
}
