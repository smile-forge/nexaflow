using System.Globalization;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The annotations of the pages (12.5). A page taken out takes its annotations with it, and a link going to such a page goes with that
/// page; a reply to, or a popup of, an annotation that went lets go of it. A link going to a page whose content was carried onto others
/// goes where its point now lies.
/// <para>
/// A page whose content is carried onto pages written anew — split into parts, placed on a sheet, set on paper — takes each annotation
/// to the part its centre lies in, a popup with the annotation it belongs to, carried with the page: its rectangle, the points it is
/// drawn through, its insets, and across a turn its appearance turned with it. Where the part is shown in more than one place, each
/// further place shows a copy of its own — never of a form's widget, since a field keeps its widgets. Every annotation stays the object
/// it is where it is first placed, so whatever else names it — a field, a structure element, another annotation — names the same one.
/// </para>
/// <para>
/// An annotation of a page inserted from another document that goes to a page of that document by a name only it knows goes to the
/// page directly, since its names are given apart from this one's.
/// </para>
/// </summary>
internal sealed class PdfAnnotationCarrier : IPdfCarrier
{
    /// <summary>The flag of an annotation kept upright however its page turns (12.5.3).</summary>
    private const int NoRotate = 16;

    /// <summary>The flag of an annotation kept its size however its page is scaled.</summary>
    private const int NoZoom = 8;

    /// <summary>What an annotation names another by, and lets go of where that one goes: what it replies to, its popup, a popup's annotation.</summary>
    private static readonly string[] LetGo = ["IRT", "Popup", "Parent"];

    /// <summary>The lists of points an annotation is drawn through, each a pair to a point.</summary>
    private static readonly string[] PointLists = ["QuadPoints", "Vertices", "L", "CL"];

    /// <summary>An annotation's appearances: normal, rollover, down.</summary>
    private static readonly string[] Appearances = ["N", "R", "D"];

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        var placed = new Dictionary<(long Page, int Listed, int At), string>();

        foreach (var page in carrying.Before)
        {
            if (page is not { } number || carrying.Gone(number)) continue;

            var listed = carrying.Lookup.Items(carrying.Lookup.Entry(carrying.Body(number), "Annots"));
            if (carrying.KeptAsIs(number)) Keep(carrying, number, listed);
            else Carry(carrying, number, listed, placed);
        }

        foreach (var made in carrying.Pages)
        {
            if (made.Sheet is null) continue;

            var annotations = new List<string>();
            foreach (var from in Origins(carrying, made))
            {
                var listed = carrying.Lookup.Items(carrying.Lookup.Entry(carrying.Body(from), "Annots"));
                for (var at = 0; at < listed.Count; at++)
                    if (placed.TryGetValue((from, at, made.At), out var written))
                        annotations.Add(written);
            }

            if (annotations.Count > 0) made.Entries["Annots"] = PdfWritten.Array(annotations);
        }

        foreach (var made in carrying.Pages)
            if (made.Source is { } source)
                Explicitly(carrying, source, made.Number);

        foreach (var annotation in carrying.AnnotationsGone) carrying.Edit.Remove(annotation);
    }

    /// <summary>The annotations of page object <paramref name="page"/>, kept as it is: those that go taken off it, the rest letting go of what went and going where their links now go.</summary>
    private static void Keep(PdfCarrying carrying, long page, IReadOnlyList<ContentNode> listed)
    {
        var kept = listed.Where(item => PdfValues.Reference(item) is { } annotation ? !carrying.AnnotationGone(annotation) : !carrying.LinksAway(item)).ToList();
        var written = kept.Select(item => PdfValues.Reference(item) is null ? Edited(carrying, item, null, null) ?? item.Print() : item.Print()).ToList();

        if (kept.Count != listed.Count || !written.SequenceEqual(kept.Select(static item => item.Print())))
            carrying.Rewrite(page, "Annots", kept.Count == 0 ? null : PdfWritten.Array(written));

        foreach (var item in kept)
        {
            if (PdfValues.Reference(item) is not { } annotation || carrying.PageOf(annotation) != page) continue;
            foreach (var (key, value) in Sets(carrying, annotation, null, null)) carrying.Edit.Set(annotation, key, value);
        }
    }

    /// <summary>
    /// The annotations of page object <paramref name="page"/> of inserted <paramref name="source"/> going to their pages directly, where they
    /// name them by a name only that document knows.
    /// </summary>
    private static void Explicitly(PdfCarrying carrying, PdfInsertedDocument source, long page)
    {
        var listed = source.Lookup.Items(source.Lookup.Entry(source.Body(page), "Annots"));
        var written = new List<string>(listed.Count);
        var changed = false;

        foreach (var item in listed)
        {
            if (PdfValues.Reference(item) is { } annotation)
            {
                carrying.Explicitly(source, annotation, "Dest");
                carrying.Explicitly(source, annotation, "A");
                written.Add(item.Print());
                continue;
            }

            var sets = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (carrying.Explicitly(source, PdfValues.Entry(item, "Dest")) is { } destination) sets["Dest"] = destination;
            if (carrying.Explicitly(source, PdfValues.Entry(item, "A")) is { } action) sets["A"] = action;

            changed |= sets.Count > 0;
            written.Add(sets.Count > 0 && item.Kind == PdfKinds.Dictionary ? PdfDictionaryText.With(item, sets) : item.Print());
        }

        if (changed) carrying.Rewrite(page, "Annots", PdfWritten.Array(written));
    }

    /// <summary>
    /// The annotations of page object <paramref name="page"/>, whose content is carried onto pages written anew: each placed where it
    /// lies, gathered into <paramref name="placed"/> by the page and place it is listed at and the page it is placed on.
    /// </summary>
    private static void Carry(PdfCarrying carrying, long page, IReadOnlyList<ContentNode> listed, Dictionary<(long Page, int Listed, int At), string> placed)
    {
        var listing = new Dictionary<long, int>();
        for (var at = 0; at < listed.Count; at++)
            if (PdfValues.Reference(listed[at]) is { } annotation)
                listing.TryAdd(annotation, at);

        for (var position = 0; position < listed.Count; position++)
        {
            var item = listed[position];
            if (PdfValues.Reference(item) is not { } annotation)
            {
                if (carrying.LinksAway(item)) continue;

                foreach (var home in carrying.Holding(page, carrying.Lookup.Resolved(item)))
                    placed[(page, position, home.At)] = Edited(carrying, item, page, home) ?? item.Print();
                continue;
            }

            if (carrying.PageOf(annotation) != page || listing[annotation] != position) continue;

            var body = carrying.Body(annotation);
            var homes = carrying.Placed(annotation);

            // A popup of an annotation a page lists is placed where it is first, and copied with it where it is copied.
            var follows = carrying.Popup(body) && carrying.PageOf(PdfValues.Reference(PdfValues.Entry(body, "Parent"))) is not null;

            for (var at = 0; at < homes.Count; at++)
            {
                var home = homes[at];
                if (at == 0)
                {
                    foreach (var (key, value) in Sets(carrying, annotation, page, home)) carrying.Edit.Set(annotation, key, value);
                    placed[(page, position, home.At)] = PdfWritten.Reference(annotation);
                    continue;
                }

                if (follows || carrying.Widget(body)) continue;

                var sets = Sets(carrying, annotation, page, home);
                sets["IRT"] = null;
                sets["StructParent"] = null;
                sets["Popup"] = null;
                var copy = carrying.Edit.Copy(annotation, sets);
                placed[(page, position, home.At)] = PdfWritten.Reference(copy);

                if (PdfValues.Reference(PdfValues.Entry(body, "Popup")) is not { } popup || carrying.Placed(popup).Count == 0) continue;

                var popupSets = Sets(carrying, popup, page, home);
                popupSets["Parent"] = PdfWritten.Reference(copy);
                popupSets["StructParent"] = null;
                var popupCopy = carrying.Edit.Copy(popup, popupSets);
                sets["Popup"] = PdfWritten.Reference(popupCopy);
                if (listing.TryGetValue(popup, out var popupListed)) placed[(page, popupListed, home.At)] = PdfWritten.Reference(popupCopy);
            }
        }
    }
    /// <summary>
    /// What changes of annotation <paramref name="annotation"/>: what it names that went let go, a link's destination going where its point
    /// now lies, and — placed on page <paramref name="home"/> from page object <paramref name="page"/> — the page it says it is on, and
    /// its geometry carried there.
    /// </summary>
    private static Dictionary<string, string?> Sets(PdfCarrying carrying, long annotation, long? page, PdfPageHome? home)
    {
        var said = carrying.Body(annotation);
        var sets = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var key in LetGo)
            if (carrying.AnnotationGone(PdfValues.Reference(PdfValues.Entry(said, key))))
                sets[key] = null;

        Retargeted(carrying, said, sets);

        if (page is { } from && home is { } to)
        {
            if (!to.Kept) sets["P"] = PdfWritten.Reference(to.Page);
            var transform = carrying.UserToUser(from, to);
            if (!transform.IsIdentity) Moved(carrying, said, from, transform, sets);
        }

        return sets;
    }

    /// <summary>An annotation written in a page's own list, as it is to be written now — null where it reads as it was.</summary>
    private static string? Edited(PdfCarrying carrying, ContentNode item, long? page, PdfPageHome? home)
    {
        if (item is not { Kind: PdfKinds.Dictionary }) return null;

        var sets = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in LetGo)
            if (carrying.AnnotationGone(PdfValues.Reference(PdfValues.Entry(item, key))))
                sets[key] = null;

        Retargeted(carrying, item, sets);

        if (page is { } from && home is { } to)
        {
            if (!to.Kept) sets["P"] = PdfWritten.Reference(to.Page);
            var transform = carrying.UserToUser(from, to);
            if (!transform.IsIdentity) Moved(carrying, item, from, transform, sets);
        }

        return sets.Count == 0 ? null : PdfDictionaryText.With(item, sets);
    }

    /// <summary>A link's destination, written in it, going where its point now lies.</summary>
    private static void Retargeted(PdfCarrying carrying, ContentNode? said, Dictionary<string, string?> sets)
    {
        if (PdfValues.Name(carrying.Lookup.Resolved(PdfValues.Entry(said, "Subtype"))) != "Link") return;

        if (PdfValues.Entry(said, "Dest") is { } destination)
        {
            if (carrying.Retargeted(destination) is { } moved) sets["Dest"] = moved;
        }
        else if (carrying.Retargeted(PdfValues.Entry(said, "A")) is { } action)
        {
            sets["A"] = action;
        }
    }

    /// <summary>
    /// An annotation's geometry carried by <paramref name="transform"/> from page object <paramref name="page"/>'s user space: its
    /// rectangle and the points it is drawn through, its insets, and across a turn its appearance turned with it. One kept upright, or
    /// its size, as its page turns or is scaled keeps its appearance and stays pinned where its top left corner, as the page shows it,
    /// now is.
    /// </summary>
    private static void Moved(PdfCarrying carrying, ContentNode? said, long page, LayoutMatrix transform, Dictionary<string, string?> sets)
    {
        var lookup = carrying.Lookup;
        if (PdfSheetGeometry.Rectangle(PdfValues.Entry(said, "Rect"), lookup) is not { } rect) return;

        var flags = (int)(PdfValues.Number(lookup.Resolved(PdfValues.Entry(said, "F"))) ?? 0);
        var upright = (flags & NoRotate) != 0;
        var keepsSize = (flags & NoZoom) != 0;

        LayoutRect moved;
        if (upright || keepsSize)
        {
            var corner = transform.Transform(TopLeftAsShown(carrying, page, rect));
            var scale = keepsSize ? 1 : PdfSheetGeometry.Scale(transform);
            var swapped = !upright && PdfSheetGeometry.SwapsAxes(transform);
            var width = (swapped ? rect.Height : rect.Width) * scale;
            var height = (swapped ? rect.Width : rect.Height) * scale;
            moved = new LayoutRect(corner.X, corner.Y - height, width, height);
        }
        else
        {
            moved = LayoutRect.Transform(rect, transform);
        }

        sets["Rect"] = PdfImpositions.Rectangle(PdfImposition.Rounded(moved));

        foreach (var key in PointLists)
            if (PdfSheetGeometry.Points(PdfSheetGeometry.Numbers(PdfValues.Entry(said, key), lookup), transform) is { } points)
                sets[key] = points;

        if (lookup.Resolved(PdfValues.Entry(said, "InkList")) is { Kind: PdfKinds.Array } ink)
        {
            var strokes = PdfValues.Items(ink).Select(stroke => PdfSheetGeometry.Points(PdfSheetGeometry.Numbers(stroke, lookup), transform)).ToList();
            if (strokes.All(static stroke => stroke is not null)) sets["InkList"] = PdfWritten.Array(strokes!);
        }

        if (!upright && !keepsSize && PdfSheetGeometry.Insets(PdfSheetGeometry.Numbers(PdfValues.Entry(said, "RD"), lookup), rect, transform) is { } insets)
            sets["RD"] = insets;

        var turn = PdfSheetGeometry.Turn(transform);
        if (turn == 0 || upright) return;

        if (Turned(carrying, PdfValues.Entry(said, "AP"), PdfSheetGeometry.Turning(transform)) is { } appearance) sets["AP"] = appearance;

        if (lookup.Resolved(PdfValues.Entry(said, "MK")) is { Kind: PdfKinds.Dictionary } characteristics)
        {
            var rotation = (int)(PdfValues.Number(lookup.Resolved(PdfValues.Entry(characteristics, "R"))) ?? 0);
            sets["MK"] = PdfDictionaryText.With(characteristics, new Dictionary<string, string?>
            {
                ["R"] = ((((rotation + turn) % 360) + 360) % 360).ToString(CultureInfo.InvariantCulture),
            });
        }
    }

    /// <summary>The corner of <paramref name="rect"/>, in page object <paramref name="page"/>'s user space, that is its top left as the page is shown.</summary>
    private static LayoutPoint TopLeftAsShown(PdfCarrying carrying, long page, LayoutRect rect)
    {
        var shown = LayoutRect.Transform(rect, carrying.OldFromUser(page));
        return carrying.OldFromUser(page).Inverted().Transform(shown.TopLeft);
    }

    /// <summary>
    /// An annotation's appearances turned by <paramref name="turning"/>: each appearance stream copied with a matrix that turns it — the
    /// fit to the annotation's rectangle carried then sizes it — so the original, which another annotation may draw, stays as it was.
    /// Null where it has none.
    /// </summary>
    private static string? Turned(PdfCarrying carrying, ContentNode? appearances, LayoutMatrix turning)
    {
        var lookup = carrying.Lookup;
        if (lookup.Resolved(appearances) is not { Kind: PdfKinds.Dictionary } dictionary) return null;

        string Stream(ContentNode value)
        {
            if (PdfValues.Reference(value) is not { } number || carrying.Body(number) is not { } stream || PdfValues.Entry(stream, "Held") is not null) return value.Print();

            var matrix = new PdfReach(new Dictionary<long, ContentNode>(), lookup.Objects).Matrix(PdfValues.Entry(stream, "Matrix"), LayoutMatrix.Identity);
            var turned = PdfImposition.Rounded(matrix * turning);
            var copy = carrying.Edit.Copy(number, new Dictionary<string, string?>
            {
                ["Matrix"] = PdfWritten.Array(new[] { turned.M11, turned.M12, turned.M21, turned.M22, turned.OffsetX, turned.OffsetY }.Select(PdfWritten.Number)),
            });
            return PdfWritten.Reference(copy);
        }

        var entries = new List<(string Key, string Value)>();
        foreach (var (key, value) in PdfValues.Entries(dictionary))
        {
            if (!Appearances.Contains(key))
                entries.Add((key, value.Print()));
            else if (!IsStream(lookup, value) && lookup.Resolved(value) is { Kind: PdfKinds.Dictionary } states)
                entries.Add((key, PdfWritten.Dictionary(PdfValues.Entries(states).Select(state => (state.Key, Stream(state.Value))))));
            else
                entries.Add((key, Stream(value)));
        }

        return PdfWritten.Dictionary(entries);
    }

    /// <summary>Whether <paramref name="value"/> names a stream.</summary>
    private static bool IsStream(PdfLookup lookup, ContentNode value) =>
        PdfValues.Reference(value) is { } number && lookup.Objects.Object(number) is { } written && written.Children.Any(static part => part.Kind == PdfKinds.Stream);
    /// <summary>The pages before the edit whose content sheet <paramref name="made"/> shows, in the order its pieces are read.</summary>
    private static IEnumerable<long> Origins(PdfCarrying carrying, PdfNewPage made) =>
        made.Sheet!.Pieces.SelectMany(static piece => piece.Origins).Select(origin => carrying.Before.ElementAtOrDefault(origin.Page)).OfType<long>().Distinct();
}
