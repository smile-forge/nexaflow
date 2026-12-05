using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Drawing;

/// <summary>A kind of thing a document can ask for that reading or drawing it does not yet carry.</summary>
public enum PdfOmissionKind
{
    /// <summary>A blend mode inside a pattern cell or a soft mask, where no page lies beneath it: drawn as Normal.</summary>
    BlendMode,

    /// <summary>A function-based shading (type 1).</summary>
    FunctionShading,

    /// <summary>A PostScript XObject, which no conforming reader draws.</summary>
    PostScript,

    /// <summary>A glyph with no outline in its font and no system font to stand in for it.</summary>
    MissingGlyph,

    /// <summary>A picture no decoder here could read.</summary>
    UndecodablePicture,

    /// <summary>An operation that could not be carried out on what it was given; what it would have drawn is missing, the rest is kept.</summary>
    DamagedContent,

    /// <summary>A resource a page names that its resources do not hold.</summary>
    MissingResource,
}

/// <summary>One thing a page asked for that was not carried, and what it was.</summary>
/// <param name="Kind">The kind of thing.</param>
/// <param name="Detail">What exactly — a blend mode's name, a shading's type, a resource's name.</param>
public readonly record struct PdfOmission(PdfOmissionKind Kind, string Detail);

/// <summary>
/// Somewhere a press on a page goes: a link annotation's area, in page space, and where it leads — an address, or a place in the
/// document.
/// </summary>
/// <param name="Area">Where on the page, in page space.</param>
/// <param name="Address">An address outside the document, or null.</param>
/// <param name="Page">The page it goes to inside the document, counted from one, or null.</param>
/// <param name="Top">How high on that page it goes, in that page's own space (PDF's, y up), where the destination says.</param>
public sealed record PdfLinkArea(LayoutRect Area, string? Address, int? Page, double? Top);

/// <summary>One page as it is drawn: its size as shown, what it draws, where its links go, and what it could not draw.</summary>
/// <param name="Size">The page as shown — its crop box, turned by its rotation — in points.</param>
/// <param name="FromUser">From the page's default user space (PDF's own, y up, before crop box and rotation) to page space.</param>
/// <param name="Content">Everything the page's content draws, then its annotations' appearances, in page space.</param>
/// <param name="Links">Where a press on the page goes.</param>
/// <param name="Omissions">What the page asked for that this reading could not carry, in the order met.</param>
public sealed record PdfPageDrawing(LayoutSize Size, LayoutMatrix FromUser, PdfDrawing Content, IReadOnlyList<PdfLinkArea> Links, IReadOnlyList<PdfOmission> Omissions)
{
    /// <summary>Whether a picture it draws was not there when it was drawn — on its way, or unreadable — so it is drawn without it.</summary>
    public bool Waiting { get; init; }
}
