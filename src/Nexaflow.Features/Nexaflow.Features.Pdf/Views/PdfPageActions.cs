using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Pdf.Views;

/// <summary>
/// What the reader adds to the ribbon a right-click on the pages opens: over an image the document holds, and can open in the image
/// editor, Edit image — the image framed while the ribbon offers it. Anything else the surface answers itself.
/// </summary>
internal sealed class PdfPageActions(PdfViewModel model, NexaTextSurface pages, PdfAreaMarker marker) : ILayoutActions
{
    /// <summary>What Edit image is called among the ribbon's verbs — and so its button's automation id, <c>Diagram_Ribbon_PdfEditImage</c>.</summary>
    internal const string EditImageVerb = "PdfEditImage";

    public bool Invoke(LayoutAct act)
    {
        if (act.Intent.Verb != EditImageVerb) return false;

        marker.Hide();
        if (ImageAt(act.At) is var (image, _)) model.EditImageCommand.Execute(image);
        return true;
    }

    public IReadOnlyList<LayoutIntent> Menu(LayoutAct act)
    {
        if (act.Gesture != LayoutGesture.ContextMenu || ImageAt(act.At) is not var (_, frame)) return [];

        marker.Show(pages.FromContent(frame));
        return [new LayoutIntent(EditImageVerb, Tip: Str.Get("Pdf.Menu.EditImage"))];
    }

    /// <summary>
    /// The editable image drawn at <paramref name="at"/>, in the content's own units, and where it stands there; null where the point is on
    /// no page, or on no image that can be edited.
    /// </summary>
    private (PdfPlacedPicture Image, LayoutRect Frame)? ImageAt(LayoutPoint at)
    {
        var onSurface = pages.FromContent(new LayoutRect(at.X, at.Y, 0, 0)).TopLeft;
        if (pages.PieceUnder(onSurface, PdfPieceKinds.Page) is not var (part, page)) return null;

        var onPage = new LayoutPoint((at.X - page.X) / PdfPageMeasure.DipsPerPoint, (at.Y - page.Y) / PdfPageMeasure.DipsPerPoint);
        if (model.EditableImageAt(part, onPage) is not { } image) return null;

        var frame = new LayoutRect(page.X + (image.Bounds.X * PdfPageMeasure.DipsPerPoint), page.Y + (image.Bounds.Y * PdfPageMeasure.DipsPerPoint),
                                   image.Bounds.Width * PdfPageMeasure.DipsPerPoint, image.Bounds.Height * PdfPageMeasure.DipsPerPoint);
        return (image, frame);
    }
}
