using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Search;

namespace Nexaflow.Features.VirtualDisk.Services;

/// <summary>
/// Walks a disk image looking for entries whose name or in-image path satisfies a query.
/// <para>
/// It exists because the contents tree is <b>lazy</b>: only the folders the user opened have ever been
/// read, so searching what is on screen would answer "is it in the three folders you clicked" — a question
/// nobody asked, and one whose empty answer reads as "not in this image".
/// </para>
/// <para>
/// Pure IO — it reads directories through <see cref="DiskImageContents"/> and never touches the page, so the whole
/// walk runs off the UI thread. Everything that bounds it lives here: a visited-folder cap, a hit cap, and
/// a cancellation token checked per folder rather than per subtree.
/// </para>
/// </summary>
internal static class DiskSearchScanner
{
    /// <param name="Matches">The entries that satisfied the query — each carries what its row needs, so the filtered tree is
    /// built from the scan alone, without a second read of the image.</param>
    internal readonly record struct ScanResult(
        IReadOnlyList<DiskEntry> Matches, int FoldersVisited, bool Truncated);

    /// <summary>
    /// Breadth-first from the image root. Breadth-first on purpose: under a cap, the matches worth keeping
    /// are the shallow ones, where a depth-first walk would spend the whole budget inside the first branch
    /// it happened to enter.
    /// </summary>
    internal static async Task<ScanResult> ScanAsync(
        DiskImageContents contents, SearchRequest request, int folderCap, int hitCap, CancellationToken ct)
    {
        var matches = new List<DiskEntry>();
        var queue   = new Queue<string>();
        queue.Enqueue(string.Empty);          // "" = the image root

        var visited   = 0;
        var truncated = false;

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            if (visited >= folderCap) { truncated = true; break; }

            var folder = queue.Dequeue();
            visited++;

            // In the order the tree first draws in, so the hit list and the filtered tree agree about what comes first.
            // A directory the filesystem driver can't read is skipped rather than reported: a damaged or partly-unsupported
            // image still has the rest of its tree worth searching.
            IReadOnlyList<DiskEntry> entries;
            try { entries = await contents.ListAsync(folder, DiskEntryOrder.ByName, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { continue; }

            foreach (var e in entries)
            {
                // Inside the loop as well as outside it: one folder can hold more entries than the whole
                // hit budget, and a cap only checked between folders would sail past it.
                if (matches.Count >= hitCap) { truncated = true; break; }

                // Name or path: a name-scoped term (a glob) is judged against the name alone, everything
                // else may be satisfied by either.
                if (request.MatchesFile(e.Name, e.InnerPath)) matches.Add(e);

                if (e.IsFolder) queue.Enqueue(e.InnerPath);
            }

            if (truncated) break;
        }

        return new ScanResult(matches, visited, truncated);
    }
}
