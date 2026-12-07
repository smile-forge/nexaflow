using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Tabular.Detection;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Tabular.Streaming;

/// <summary>
/// Streaming reader for the windowed-display path. Always scans from the file start: the
/// previous anchor-based fast-forward was unreliable because <see cref="StreamReader"/>
/// buffers ahead, so <c>BaseStream.Position</c> at any point is somewhere past where
/// <c>ReadLine</c> has logically consumed, by whatever bytes remain in the buffer. The
/// anchors it wrote were therefore mostly wrong and caused subsequent windows to label
/// rows incorrectly (which then cascaded into the EOF-clamp shrinking <c>KnownRowCount</c>
/// and the viewport going blank). Full-file scans cost O(rows) per scroll change but
/// always return the right rows.
/// </summary>
public sealed class RowWindowReader : ITabularRowSource
{
    /// <summary>How many found rows are handed on at once, at most.</summary>
    private const int FoundBatch = 4096;

    /// <summary>How long, in milliseconds, found rows wait to be handed on, at most.</summary>
    private const long FoundInterval = 200;

    private readonly IVirtualFileSystem _vfs;
    private readonly string    _path;
    private readonly Encoding  _encoding;
    private readonly int       _bomBytes;
    private readonly DataShape _shape;
    private          int?      _knownRowCount;
    private readonly object    _knownLock = new();

    public int? KnownRowCount
    {
        get { lock (_knownLock) return _knownRowCount; }
    }

    /// <summary>Called by <see cref="RowCounter"/> when the full count finishes.</summary>
    public void SetKnownRowCount(int count)
    {
        lock (_knownLock) _knownRowCount = count;
    }

    public RowWindowReader(IVirtualFileSystem vfs, string filePath, Encoding encoding, int bomBytes, DataShape shape)
    {
        _vfs      = vfs;
        _path     = filePath;
        _encoding = encoding;
        _bomBytes = bomBytes;
        _shape    = shape;
    }

    public Task<List<HydratedRow>> GetVisibleAsync(
        int fromRow, int maxVisible, RowFilter filter, CancellationToken ct)
    {
        return Task.Run(() => ScanForVisibleAsync(fromRow, maxVisible, filter, ct), CancellationToken.None);
    }

    public Task FindAsync(RowFilter filter, Action<IReadOnlyList<int>> found, CancellationToken ct)
        => Task.Run(() => FindRowsAsync(filter, found, ct), CancellationToken.None);

    /// <summary>
    /// Collects up to <paramref name="maxVisible"/> filter-passing rows whose absolute index is ≥ <paramref name="fromRow"/>. Cancellation
    /// is cooperative — when triggered the scan returns whatever it has so far and the caller checks the token before committing the result.
    /// </summary>
    private async Task<List<HydratedRow>> ScanForVisibleAsync(int fromRow, int maxVisible, RowFilter filter, CancellationToken ct)
    {
        var result = new List<HydratedRow>(maxVisible);
        await ScanAsync(fromRow, (index, cells) =>
        {
            if (filter(cells)) result.Add(new HydratedRow(index, cells));
            return result.Count < maxVisible;
        }, ct);
        return result;
    }

    /// <summary>Every row the filter passes, handed on in batches — at most <see cref="FoundBatch"/>, and no later than
    /// <see cref="FoundInterval"/> after the first of them was found.</summary>
    private async Task FindRowsAsync(RowFilter filter, Action<IReadOnlyList<int>> found, CancellationToken ct)
    {
        var batch = new List<int>();
        var since = Environment.TickCount64;
        await ScanAsync(0, (index, cells) =>
        {
            if (filter(cells))
            {
                if (batch.Count == 0) since = Environment.TickCount64;
                batch.Add(index);
            }
            if (batch.Count >= FoundBatch || batch.Count > 0 && Environment.TickCount64 - since >= FoundInterval)
            {
                found(batch.ToArray());
                batch.Clear();
            }
            return true;
        }, ct);
        if (batch.Count > 0 && !ct.IsCancellationRequested) found(batch.ToArray());
    }

    /// <summary>
    /// Reads the data section from its start, handing each row from <paramref name="fromRow"/> on, transformed, to <paramref name="take"/>
    /// until it says to stop, the file ends, or <paramref name="ct"/> is cancelled. A file that goes away mid-read ends the read.
    /// </summary>
    private async Task ScanAsync(int fromRow, Func<int, string[], bool> take, CancellationToken ct)
    {
        try
        {
            // Not cancelled by ct: a cancelled scan still returns what it has, and the caller decides.
            await using var fs = await _vfs.OpenReadAsync(_path, ReadIntent.Sequential, CancellationToken.None);
            fs.Position  = _bomBytes;
            using var sr = new StreamReader(fs, _encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 16384);

            for (int i = 0; i < _shape.LeadingCommentCount; i++)
                if (sr.ReadLine() is null) return;
            if (_shape.RawShape.HasHeader)
                if (sr.ReadLine() is null) return;

            int rowIdx = 0;
            string? line;
            int sinceCancelCheck = 0;
            while ((line = sr.ReadLine()) is not null)
            {
                if (++sinceCancelCheck >= 32)
                {
                    if (ct.IsCancellationRequested) return;
                    sinceCancelCheck = 0;
                }
                if (rowIdx >= fromRow)
                {
                    var raw = SmallFileLoader.TokenizeRow(line, _shape.RawShape);
                    if (!take(rowIdx, _shape.HydrateRow(raw))) return;
                }
                rowIdx++;
            }
        }
        catch (IOException) { /* file disappeared mid-scan — return partial */ }
    }

    public void Dispose() { /* no resources held between calls */ }
}
