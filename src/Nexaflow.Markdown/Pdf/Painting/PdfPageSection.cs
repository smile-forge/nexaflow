using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// One page's stretch of a PDF written as text, read for what it says of the page: the objects written in it, the page's own
/// dictionary among them, and how the page is shown (<see cref="PdfPageBox"/>).
/// </summary>
internal sealed class PdfPageSection
{
    /// <param name="section">The stretch, as read (<see cref="PdfKinds.Page"/>).</param>
    /// <param name="objects">Every object of the reading, where the page names one it does not hold; null to know only its own.</param>
    public PdfPageSection(ContentNode section, PdfObjects? objects)
    {
        var own = new Dictionary<long, ContentNode>();
        foreach (var written in section.Children.Where(static part => part.Kind == PdfKinds.Object))
            if (PdfValues.Number(written.Part(PdfRoles.ObjectNumber)) is { } number) own.TryAdd((long)number, written);

        Reach = new PdfReach(own, objects);

        var page = own.Values.FirstOrDefault(written => Reach.Name(written.Part(Roles.Body), "Type") == "Page") ?? own.Values.FirstOrDefault();
        Dictionary = page?.Part(Roles.Body);
        Box = PdfPageBox.Of(Dictionary, Reach);
    }

    /// <summary>The objects the page reaches.</summary>
    public PdfReach Reach { get; }

    /// <summary>The page's own dictionary, or null where the stretch holds none.</summary>
    public ContentNode? Dictionary { get; }

    /// <summary>How the page is shown.</summary>
    public PdfPageBox Box { get; }
}

/// <summary>How a page is shown (14.11.2): its crop box, never past its media box, turned by its rotation.</summary>
/// <param name="Size">The page as shown, in points.</param>
/// <param name="FromUser">From the page's own space (y up) to the page as shown (y down, its crop box's corner at the origin).</param>
internal readonly record struct PdfPageBox(LayoutSize Size, LayoutMatrix FromUser)
{
    /// <summary>A page that does not say its size: US Letter, as readers take it (7.7.3.3).</summary>
    private static readonly LayoutRect Letter = new(0, 0, 612, 792);

    /// <summary>How the page <paramref name="dictionary"/> describes is shown.</summary>
    public static PdfPageBox Of(ContentNode? dictionary, PdfReach reach)
    {
        var media = reach.Rectangle(PdfValues.Entry(dictionary, "MediaBox")) ?? Letter;
        var crop = reach.Rectangle(PdfValues.Entry(dictionary, "CropBox")) is { } cropped
                   && LayoutRect.Intersect(cropped, media) is { IsEmpty: false, Width: > 0, Height: > 0 } inside
            ? inside
            : media;

        var turns = (((int)Math.Round(reach.Number(dictionary, "Rotate", 0) / 90) % 4) + 4) % 4;
        var size = turns % 2 == 1 ? new LayoutSize(crop.Height, crop.Width) : new LayoutSize(crop.Width, crop.Height);

        return new PdfPageBox(size, Turned(crop, turns));
    }

    /// <summary>How page <paramref name="index"/> of <paramref name="objects"/> is shown: read from its dictionary alone, nothing it draws.</summary>
    public static PdfPageBox Of(PdfObjects objects, int index) =>
        Of(objects.PageObject(index) is { } page ? objects.Object(page)?.Part(Roles.Body) : null, new PdfReach(new Dictionary<long, ContentNode>(), objects));

    /// <summary>From a page's own space to the page as shown, turned clockwise by <paramref name="turns"/> quarters.</summary>
    private static LayoutMatrix Turned(LayoutRect crop, int turns)
    {
        var flat = new LayoutMatrix(1, 0, 0, -1, -crop.X, crop.Bottom);
        var (width, height) = (crop.Width, crop.Height);

        return flat * turns switch
        {
            1 => new LayoutMatrix(0, 1, -1, 0, height, 0),
            2 => new LayoutMatrix(-1, 0, 0, -1, width, height),
            3 => new LayoutMatrix(0, -1, 1, 0, 0, width),
            _ => LayoutMatrix.Identity,
        };
    }
}
