using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pdf;

namespace Nexaflow.Markdown.Layout.Pdf;

/// <summary>
/// Lays the pages of a PDF out onto the layout tree: each page as its stage worked it out (<see cref="PdfDrawnPage"/>), on its paper,
/// one under another with room round each (<see cref="PdfPageLaying"/>, <see cref="PdfPageMeasure"/>).
///
/// <para>
/// <b>A page is laid once, at its own size</b> — a point is 1/72 inch and a device-independent pixel 1/96 — and zooming it is the
/// element's scale, never a new layout: its marks are outlines, so a page laid once is sharp at every size.
/// </para>
/// <para>
/// <b>Nothing a page draws is anything a reader typed.</b> Its words — laid over its glyphs, invisible — stand for the strings that
/// set them, so what is chosen, found and copied on a page is a place in what was read.
/// </para>
/// </summary>
public sealed class PdfPagesBuilder(ContentReading reading, EditState state, LayoutStyle style, bool isReadOnly, ILayoutMedium medium,
                                    LayoutHost host)
    : ContentBuilder(reading, state, style, isReadOnly, medium, host)
{
    protected override Laid Build()
    {
        var build = new LayoutBuilder(Medium);
        build.Open(PdfPieceKinds.Pages);

        var (wide, tall) = (0.0, 0.0);
        foreach (var page in Reading.Root.Children)
        {
            if (page.Node is not PdfDrawnPage drawn) continue;

            var size = drawn.Drawing.Size;
            PdfPageLaying.Page(build, Medium, Style, page, drawn.Drawing, new LayoutPoint(PdfPageMeasure.Margin, tall + PdfPageMeasure.Margin));

            wide = Math.Max(wide, PdfPageMeasure.Wide(size));
            tall += PdfPageMeasure.Tall(size);
        }

        build.Close();
        return new Laid(build.Seal(), wide, tall, []);
    }

    /// <summary>How the source of a document that will not lay out is set — never, since every page draws what it can.</summary>
    protected override LayoutCharacters Characters => new(Style.Face("Cascadia Code, Consolas, monospace"), 13, Style.Text);

    /// <summary>A page is drawn at its own size, whatever room it lands in.</summary>
    protected override double Within(double room) => double.PositiveInfinity;
}

/// <summary>How much room laid pages take (<see cref="PdfPagesBuilder"/>): each at its own size, with room round it.</summary>
public static class PdfPageMeasure
{
    /// <summary>Device-independent pixels to a point.</summary>
    public const double DipsPerPoint = 96.0 / 72.0;

    /// <summary>The room round every page, in device-independent pixels: twice it between two pages.</summary>
    public const double Margin = 8;

    /// <summary>How wide a page of <paramref name="size"/> points comes to laid, its room either side included.</summary>
    public static double Wide(LayoutSize size) => (size.Width * DipsPerPoint) + (2 * Margin);

    /// <summary>How tall a page of <paramref name="size"/> points comes to laid, its room above and below included.</summary>
    public static double Tall(LayoutSize size) => (size.Height * DipsPerPoint) + (2 * Margin);

    /// <summary>
    /// How tall the pages a unit holds come to, said from what was read of each without drawing it (<see cref="ContentLanguage.UnitHeight"/>):
    /// its size as shown and the room round it. A page always says its size — the document's reader writes its boxes out as they are.
    /// </summary>
    public static double UnitHeight(ContentNode unit, LayoutStyle style, ILayoutMedium medium, double? wrapsIn)
    {
        var tall = 0.0;
        foreach (var section in unit.Children)
            if (section.Kind == PdfKinds.Page)
                tall += Tall(section is PdfDrawnPage drawn ? drawn.Drawing.Size : new PdfPageSection(section, null).Box.Size);

        return tall;
    }
}

/// <summary>The pieces laid pages are made of.</summary>
public static class PdfPieceKinds
{
    /// <summary>Every page laid, one under another.</summary>
    public const string Pages = "pdf-pages";

    /// <summary>One page: its paper, and everything on it.</summary>
    public const string Page = "pdf-page";

    /// <summary>Content drawn through one clip, fade, mask or blend.</summary>
    public const string Group = "pdf-group";

    /// <summary>Paths, pictures and shadings painted one after another, between the pieces before and after them.</summary>
    public const string Ink = "pdf-ink";

    /// <summary>One run of text: its glyphs, and over them the words they say.</summary>
    public const string Text = "pdf-text";

    /// <summary>Somewhere a press goes.</summary>
    public const string Link = "pdf-link";
}
