using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The annotations of the pages kept (12.5). A page taken out takes its annotations with it, and a link going to such a page goes
/// with that page; a reply to, or a popup of, an annotation that went lets go of it. Every other annotation stays the object it is,
/// so whatever else names it — a field, a structure element, another annotation — names the same one.
/// </summary>
internal sealed class PdfAnnotationCarrier : IPdfCarrier
{
    /// <summary>What an annotation names another by, and lets go of where that one goes: what it replies to, its popup, a popup's annotation.</summary>
    private static readonly string[] LetGo = ["IRT", "Popup", "Parent"];

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        foreach (var page in carrying.Before)
        {
            if (page is not { } number || carrying.Gone(number)) continue;

            var listed = carrying.Lookup.Items(carrying.Lookup.Entry(carrying.Body(number), "Annots"));
            var kept = listed.Where(item => PdfValues.Reference(item) is { } annotation ? !carrying.AnnotationGone(annotation) : !carrying.LinksAway(item)).ToList();

            if (kept.Count != listed.Count)
                carrying.Rewrite(number, "Annots", kept.Count == 0 ? null : PdfWritten.Array(kept.Select(static item => item.Print())));

            foreach (var item in kept)
            {
                if (PdfValues.Reference(item) is not { } annotation) continue;

                var said = carrying.Body(annotation);
                foreach (var key in LetGo)
                    if (carrying.AnnotationGone(PdfValues.Reference(PdfValues.Entry(said, key))))
                        carrying.Edit.Set(annotation, key, null);
            }
        }

        foreach (var annotation in carrying.AnnotationsGone) carrying.Edit.Remove(annotation);
    }
}
