using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Tabular.Detection;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Tabular.Streaming;

/// <summary>
/// Loads an entire file (&lt; 100 KB) into memory and serves windowed views from the in-memory list. The list is what makes Small mode
/// sortable: the rows are served in the order last asked for, and the file's own order is kept to go back to.
/// </summary>
public sealed class SmallFileLoader : ITabularRowSource
{
    private readonly List<string[]> _fileOrder;
    private          List<string[]> _rows;
    private readonly DataShape      _shape;
    public int? KnownRowCount => _rows.Count;
    public IReadOnlyList<string[]> RawRows => _rows;

    /// <summary>The file read in one go — it is small, and on a location one read is one round trip — and its rows parsed.</summary>
    public static async Task<SmallFileLoader> LoadAsync(IVirtualFileSystem vfs, string filePath, Encoding encoding, int bomBytes,
                                                        DataShape shape, CancellationToken ct = default)
    {
        var bytes = await vfs.ReadAllBytesAsync(filePath, ct);
        return new SmallFileLoader(new MemoryStream(bytes, writable: false), encoding, bomBytes, shape);
    }

    private SmallFileLoader(Stream content, Encoding encoding, int bomBytes, DataShape shape)
    {
        _shape     = shape;
        _fileOrder = new List<string[]>(1024);
        _rows      = _fileOrder;

        using var fs = content;
        fs.Position  = bomBytes;
        using var sr = new StreamReader(fs, encoding, detectEncodingFromByteOrderMarks: false);
        int  commentsLeft = shape.LeadingCommentCount;
        bool firstSkipped = false;

        string? line;
        while ((line = sr.ReadLine()) is not null)
        {
            if (commentsLeft > 0) { commentsLeft--; continue; }
            if (!firstSkipped && shape.HasHeader) { firstSkipped = true; continue; }
            string[] cells = TokenizeRow(line, shape.RawShape);
            _fileOrder.Add(cells);
        }
    }

    /// <summary>Orders the rows by a typed comparer, starting from the file's own order. Small-mode only.</summary>
    public void Sort(System.Comparison<string[]> comparison)
    {
        var sorted = new List<string[]>(_fileOrder);
        sorted.Sort(comparison);
        _rows = sorted;
    }

    /// <summary>
    /// Sorts by a single hydrated column, starting from the file's own order. Hydrates each raw row once to extract its sort key, then sorts
    /// an index permutation — so the actual rearrangement is O(N log N) comparisons on string keys instead of re-hydrating per comparison.
    /// </summary>
    public void SortByHydratedColumn(int hydratedColumnIndex, System.Comparison<string> keyComparer)
    {
        var keys = new string[_fileOrder.Count];
        for (int i = 0; i < _fileOrder.Count; i++)
        {
            var hyd = _shape.HydrateRow(_fileOrder[i]);
            keys[i] = hydratedColumnIndex < hyd.Length ? hyd[hydratedColumnIndex] : string.Empty;
        }
        var perm = new int[_fileOrder.Count];
        for (int i = 0; i < perm.Length; i++) perm[i] = i;
        // Ties keep their file order, so a sort says the same thing every time it is asked for.
        System.Array.Sort(perm, (ia, ib) => keyComparer(keys[ia], keys[ib]) is var order and not 0 ? order : ia.CompareTo(ib));
        var sorted = new List<string[]>(_fileOrder.Count);
        foreach (var p in perm) sorted.Add(_fileOrder[p]);
        _rows = sorted;
    }

    /// <summary>Puts the rows back in the file's own order.</summary>
    public void RestoreFileOrder() => _rows = _fileOrder;

    public Task<List<HydratedRow>> GetVisibleAsync(
        int fromRow, int maxVisible, RowFilter filter, CancellationToken ct)
    {
        var result = new List<HydratedRow>(maxVisible);
        for (int i = System.Math.Max(0, fromRow); i < _rows.Count && result.Count < maxVisible; i++)
        {
            if ((i & 0x1F) == 0 && ct.IsCancellationRequested) break;
            var hydrated = Hydrate(_rows[i]);
            if (filter(hydrated)) result.Add(new HydratedRow(i, hydrated));
        }
        return Task.FromResult(result);
    }

    /// <summary>Every row the filter passes, in the order the rows are served, handed on at once — they are all in memory.</summary>
    public Task FindAsync(RowFilter filter, System.Action<IReadOnlyList<int>> found, CancellationToken ct)
    {
        var hits = new List<int>();
        for (int i = 0; i < _rows.Count; i++)
        {
            if ((i & 0x1F) == 0 && ct.IsCancellationRequested) return Task.CompletedTask;
            if (filter(Hydrate(_rows[i]))) hits.Add(i);
        }
        found(hits);
        return Task.CompletedTask;
    }

    public void Dispose() { /* nothing to release */ }

    private string[] Hydrate(string[] raw) => _shape.HydrateRow(raw);

    public static string[] TokenizeRow(string line, CsvShape shape)
    {
        if (shape.FixedWidthBoundaries is { Count: > 0 } b)
        {
            var arr = new string[b.Count];
            for (int c = 0; c < b.Count; c++)
            {
                int start = b[c];
                int end   = c + 1 < b.Count ? b[c + 1] : line.Length;
                if (start >= line.Length) { arr[c] = string.Empty; continue; }
                if (end > line.Length) end = line.Length;
                arr[c] = line[start..end].Trim();
            }
            return arr;
        }
        if (shape.Separator is char sep)
            return CsvTokenizer.Split(line, sep, shape.Quote);
        return new[] { line };
    }
}
