using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Layout.Docx.Charts;
using Nexaflow.Markdown.Layout.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx;

internal sealed partial class DocxObjects
{
    /// <summary>
    /// A chart, drawn from what its part was read to say (<see cref="DocxChartSpace"/>) — nothing where the part is missing or holds no chart,
    /// the drawing's box left as it is.
    /// </summary>
    partial void Charted(LayoutBuilder build, ContentPart part, DrawingChart chart, LayoutRect box, DrawingCanvas canvas, string inPart)
    {
        if (DocxParts.Named(Builder.Document, chart.Part) is not { } chartPart) return;

        foreach (var child in chartPart.Children)
            if (child.Node is DocxChartSpace space)
            {
                ChartPainter.Paint(build, space.Chart, child, box, canvas, Types);
                return;
            }
    }
}
