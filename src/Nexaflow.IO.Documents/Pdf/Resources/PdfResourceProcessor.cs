using Nexaflow.Markdown.Layout;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Geometry;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.PdfFonts;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.XObjects;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// PdfPig's content processor turned to answering one question at a time rather than drawing a page: the picture a name stands
/// for (<see cref="Named"/>), a picture written into a page's content (<see cref="Inline"/>), and where a glyph set top to bottom
/// stands and how far it moves the pen (<see cref="Measure"/>). PdfPig reads pictures and sets vertical text only as a processor
/// does, so the questions are put as the operations that ask them; everything else a page could do is left undone, since no page
/// is ever run through it.
/// <para>Used only while the document's <see cref="PdfDocumentResources.Reading"/> is held, with the resources asked about loaded.</para>
/// </summary>
internal sealed class PdfResourceProcessor : BaseStreamProcessor<PdfResourceHook.Unmade>
{
    private static readonly NameToken Subtype = NameToken.Create("Subtype");
    private static readonly NameToken Image = NameToken.Create("Image");

    private IPdfImage? _picture;
    private TransformationMatrix? _glyphAt;

    public PdfResourceProcessor(PdfResourceHook hook)
        : base(1, hook.ResourceStore, hook.PdfScanner, hook.PageContentParser, hook.FilterProvider,
               new CropBox(new PdfRectangle(0, 0, 1, 1)), UserSpaceUnit.Default, new PageRotationDegrees(0),
               TransformationMatrix.Identity, null, hook.ParsingOptions, CancellationToken.None)
    {
    }

    /// <summary>The picture <paramref name="name"/> stands for among the loaded resources; null where it is no picture.</summary>
    public IPdfImage? Named(NameToken name)
    {
        _picture = null;
        if (!ResourceStore.TryGetXObject(name, out var stream)
            || !stream.StreamDictionary.Data.TryGetValue(Subtype.Data, out var subtype) || !Image.Equals(subtype))
            return null;

        ApplyXObject(name);
        return Taken();
    }

    /// <summary>The picture <paramref name="properties"/> and <paramref name="data"/> write into a page's content.</summary>
    public IPdfImage? Inline(IReadOnlyDictionary<NameToken, IToken> properties, byte[] data)
    {
        _picture = null;
        BeginInlineImage();
        SetInlineImageProperties(properties);
        EndInlineImage(data);
        return Taken();
    }

    /// <summary>
    /// The code <paramref name="code"/> of the font <paramref name="font"/>, set at a size of one: where its glyph stands from the
    /// pen (the opposite of the position vector the font gives it, 9.7.4.3) and how far it moves the pen down.
    /// </summary>
    public (LayoutVector Origin, double Advance) Measure(NameToken font, byte[] code)
    {
        _glyphAt = null;
        SetFontAndSize(font, 1);
        BeginText();
        ShowText(new MemoryInputBytes(code));
        var moved = TextMatrices.TextMatrix;
        EndText();

        return _glyphAt is { } at ? (new LayoutVector(-at.E, -at.F), moved.F) : default;
    }

    /// <summary>The function the soft mask the graphics state <paramref name="state"/> sets transfers through; null where it has none.</summary>
    public UglyToad.PdfPig.Functions.PdfFunction? Transfer(NameToken state)
    {
        PushState();
        try
        {
            SetNamedGraphicsState(state);
            return GetCurrentState().SoftMask?.TransferFunction;
        }
        finally
        {
            PopState();
        }
    }

    private IPdfImage? Taken()
    {
        var taken = _picture;
        _picture = null;
        return taken;
    }

    public override PdfResourceHook.Unmade Process(int pageNumberCurrent, IReadOnlyList<IGraphicsStateOperation> operations) =>
        throw new NotSupportedException("The processor answers one question at a time; it runs no page.");

    public override void RenderGlyph(IFont font, CurrentGraphicsState currentState, double fontSize, double pointSize, int code,
        string unicode, long currentOffset, in TransformationMatrix renderingMatrix, in TransformationMatrix textMatrix,
        in TransformationMatrix transformationMatrix, CharacterBoundingBox characterBoundingBox) =>
        _glyphAt ??= textMatrix;

    protected override void RenderXObjectImage(XObjectContentRecord xObjectContentRecord) =>
        _picture = XObjectFactory.ReadImage(xObjectContentRecord, PdfScanner, FilterProvider, ResourceStore, ParsingOptions);

    protected override void RenderInlineImage(InlineImage inlineImage) => _picture = inlineImage;

    // A question is never a path, a clip, marked content or a shading: what a page would draw with them is not asked here.

    public override void BeginSubpath()
    {
    }

    public override PdfPoint? CloseSubpath() => null;

    public override void StrokePath(bool close)
    {
    }

    public override void FillPath(FillingRule fillingRule, bool close)
    {
    }

    public override void FillStrokePath(FillingRule fillingRule, bool close)
    {
    }

    public override void MoveTo(double x, double y)
    {
    }

    public override void BezierCurveTo(double x2, double y2, double x3, double y3)
    {
    }

    public override void BezierCurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
    {
    }

    public override void LineTo(double x, double y)
    {
    }

    public override void Rectangle(double x, double y, double width, double height)
    {
    }

    public override void EndPath()
    {
    }

    public override void ClosePath()
    {
    }

    public override void ModifyClippingIntersect(FillingRule clippingRule)
    {
    }

    protected override void ClipToRectangle(PdfRectangle rectangle, FillingRule clippingRule)
    {
    }

    public override void BeginMarkedContent(NameToken name, NameToken? propertyDictionaryName, DictionaryToken? properties)
    {
    }

    public override void EndMarkedContent()
    {
    }

    public override void PaintShading(NameToken shadingName)
    {
    }
}
