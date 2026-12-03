using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// Article threads (12.4.3). Each thread keeps the beads on the pages kept, closed again into a ring in the order they ran; a thread
/// left with no bead goes with its pages.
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
            if (kept.Count == beads.Count) continue;

            carrying.Edit.Set(number, "F", PdfWritten.Reference(kept[0]));
            carrying.Edit.Set(kept[0], "T", PdfWritten.Reference(number));
            for (var at = 0; at < kept.Count; at++)
            {
                carrying.Edit.Set(kept[at], "N", PdfWritten.Reference(kept[(at + 1) % kept.Count]));
                carrying.Edit.Set(kept[at], "V", PdfWritten.Reference(kept[(at - 1 + kept.Count) % kept.Count]));
            }
        }

        if (threads.Count != listed.Count)
            carrying.Rewrite(root, "Threads", threads.Count == 0 ? null : PdfWritten.Array(threads.Select(static thread => thread.Print())));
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
