using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// Article threads (12.4.3). Each thread keeps the beads on the pages kept, closed again into a ring in the order they ran; a thread
/// left with no bead goes with its pages. The threads of a document whose pages are inserted follow this one's, their beads on the
/// pages they were on.
/// </summary>
internal sealed class PdfThreadCarrier : IPdfCarrier
{
    /// <summary>How many beads are read round one thread: past any real article.</summary>
    private const int Most = 100_000;

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root) return;

        var listed = carrying.Lookup.Items(PdfValues.Entry(carrying.Catalog, "Threads"));
        var threads = new List<ContentNode>();
        var on = new Dictionary<int, List<long>>();

        foreach (var thread in listed)
        {
            if (PdfValues.Reference(thread) is not { } number)
            {
                threads.Add(thread);
                continue;
            }

            var beads = Beads(carrying, carrying.Body(number));
            var kept = beads.Where(bead => !carrying.Gone(PdfValues.Reference(PdfValues.Entry(carrying.Body(bead), "P")))).ToList();
            foreach (var bead in beads.Except(kept)) carrying.Edit.Remove(bead);

            if (beads.Count > 0 && kept.Count == 0)
            {
                carrying.Edit.Remove(number);
                continue;
            }

            threads.Add(thread);
            foreach (var bead in kept) Place(carrying, bead, on);
            if (kept.Count == beads.Count) continue;

            carrying.Edit.Set(number, "F", PdfWritten.Reference(kept[0]));
            carrying.Edit.Set(kept[0], "T", PdfWritten.Reference(number));
            for (var at = 0; at < kept.Count; at++)
            {
                carrying.Edit.Set(kept[at], "N", PdfWritten.Reference(kept[(at + 1) % kept.Count]));
                carrying.Edit.Set(kept[at], "V", PdfWritten.Reference(kept[(at - 1 + kept.Count) % kept.Count]));
            }
        }

        var joined = new List<ContentNode>();
        foreach (var source in carrying.Inserted)
        {
            var theirs = PdfValues.Entry(source.Catalog, "Threads");
            joined.AddRange(source.Lookup.Items(theirs));
            carrying.LetGo(source, theirs);
        }

        if (threads.Count != listed.Count || joined.Count > 0)
            carrying.Rewrite(root, "Threads", threads.Count + joined.Count == 0 ? null : PdfWritten.Array(threads.Concat(joined).Select(static thread => thread.Print())));

        foreach (var (at, beads) in on) carrying.Pages[at].Entries["B"] = PdfWritten.Array(beads.Select(PdfWritten.Reference));
    }

    /// <summary>
    /// A bead on a page whose content was carried onto pages written anew, put on the one its centre lies on, its rectangle carried there
    /// — and gathered into <paramref name="on"/>, the beads each such page lists.
    /// </summary>
    private static void Place(PdfCarrying carrying, long bead, Dictionary<int, List<long>> on)
    {
        var said = carrying.Body(bead);
        if (PdfValues.Reference(PdfValues.Entry(said, "P")) is not { } page || !carrying.Carried(page)) return;

        var rect = PdfSheetGeometry.Rectangle(PdfValues.Entry(said, "R"), carrying.Lookup);
        var centre = rect is { } box ? new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2)) : default;
        if ((rect is null ? carrying.Homes(page).FirstOrDefault() : carrying.HomeOf(page, centre)) is not { } home) return;

        carrying.Edit.Set(bead, "P", PdfWritten.Reference(home.Page));
        if (rect is { } moved) carrying.Edit.Set(bead, "R", PdfImpositions.Rectangle(PdfImposition.Rounded(LayoutRect.Transform(moved, carrying.UserToUser(page, home)))));

        if (!on.TryGetValue(home.At, out var beads)) on[home.At] = beads = [];
        beads.Add(bead);
    }

    /// <summary>A thread's beads, from its first round the ring, each once.</summary>
    private static List<long> Beads(PdfCarrying carrying, ContentNode? thread)
    {
        var beads = new List<long>();
        var seen = new HashSet<long>();

        var at = PdfValues.Reference(PdfValues.Entry(thread, "F"));
        while (at is { } bead && beads.Count < Most && seen.Add(bead) && carrying.Body(bead) is { } said)
        {
            beads.Add(bead);
            at = PdfValues.Reference(PdfValues.Entry(said, "N"));
        }

        return beads;
    }
}
