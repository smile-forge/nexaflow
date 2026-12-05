using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>Where on a page each marked content its own streams name lies (14.6) — what a page edit sends to the part it lies in.</summary>
internal static class PdfMarkedPlaces
{
    /// <summary>
    /// Where each marked content of page object <paramref name="page"/> lies, by its identifier, in points as the page is shown — what is
    /// drawn between its opening and its close; text is placed only where <paramref name="resources"/> answers for its fonts.
    /// </summary>
    public static IReadOnlyDictionary<int, LayoutRect> Of(PdfObjects objects, long page, IPdfResources? resources)
    {
        var reach = new PdfReach(new Dictionary<long, ContentNode>(), objects);
        var dictionary = objects.Object(page)?.Part(Roles.Body);
        var box = PdfPageBox.Of(dictionary, reach);
        var log = new PdfPaintingLog(PdfOptionalShown.From(objects.Catalog(), reach), resources?.PicturesArrived ?? 0) { Marked = [] };

        var contents = PdfValues.Entry(dictionary, "Contents");
        var streams = (reach.Resolved(contents) is { Kind: PdfKinds.Array } array ? PdfValues.Items(array) : contents is null ? [] : [contents])
                      .Select(reach.Operations).OfType<ContentNode>().ToList();

        resources?.Reading(objects);
        new PdfPainting(reach, resources, box.FromUser, log, onPage: true, new LayoutRect(box.Size)).Paint(streams, PdfValues.Entry(dictionary, "Resources"), LayoutMatrix.Identity);
        return log.Marked;
    }
}
