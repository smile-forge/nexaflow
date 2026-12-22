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
/// <para>
/// The reader is not thrown away between windows, though: a window read from a row at or past where the last one stopped reads on from
/// there with the same reader — so a copy going down a selection a run at a time, or a view scrolling down, reads the file once rather
/// than once per run. It holds the file open only while reads follow one another, and lets go of it once they stop.
/// </para>
/// </summary>
public sealed class RowWindowReader : ITabularRowSource
{
    /// <summary>How long the reader is kept after a window read, for the next to read on from it.</summary>
    private static readonly TimeSpan CursorKept = TimeSpan.FromMilliseconds(500);

    // The reader left where the last window read stopped, and the row it reads next; one window read at a time uses it.
    private readonly SemaphoreSlim _cursorGate = new(1, 1);
    private RowCursor? _cursor;
    private CancellationTokenSource? _cursorRelease;

    /// <summary>The letting go of the reader the last window read left, over once the file is closed — or once a later read took it up.</summary>
    internal Task LettingGo { get; private set; } = Task.CompletedTask;
    private bool _disposed;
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
        await _cursorGate.WaitAsync(CancellationToken.None);
        try
        {
            if (_disposed) return result;
            _cursorRelease?.Cancel();

            // Read on from where the last read stopped where this one starts at or past it; else from the start.
            if (_cursor is not { } cursor || cursor.Next > fromRow)
            {
                _cursor?.Dispose();
                _cursor = cursor = await OpenCursorAsync();
            }

            string? line;
            int sinceCancelCheck = 0;
            while ((line = cursor.Reader.ReadLine()) is not null)
            {
                var index = cursor.Next++;
                if (++sinceCancelCheck >= 32)
                {
                    if (ct.IsCancellationRequested) break;
                    sinceCancelCheck = 0;
                }
                if (index < fromRow) continue;

                var cells = _shape.HydrateRow(SmallFileLoader.TokenizeRow(line, _shape.RawShape));
                if (filter(cells)) result.Add(new HydratedRow(index, cells));
                if (result.Count >= maxVisible) break;
            }
            ReleaseCursorLater();
        }
        catch (IOException)
        {
            // The file went away mid-read: what was read is returned, and the next read starts afresh.
            _cursor?.Dispose();
            _cursor = null;
        }
        finally
        {
            _cursorGate.Release();
        }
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

    /// <summary>A reader at the first row of the data, past the comment lines and the header.</summary>
    private async Task<RowCursor> OpenCursorAsync()
    {
        var stream = await _vfs.OpenReadAsync(_path, ReadIntent.Sequential, CancellationToken.None);
        stream.Position = _bomBytes;
        var reader = new StreamReader(stream, _encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 16384);
        var cursor = new RowCursor(reader);
        for (int i = 0; i < _shape.LeadingCommentCount; i++) reader.ReadLine();
        if (_shape.RawShape.HasHeader) reader.ReadLine();
        return cursor;
    }

    /// <summary>The reader is let go of — the file closed — once no read has followed this one for <see cref="CursorKept"/>.</summary>
    private void ReleaseCursorLater()
    {
        var release = new CancellationTokenSource();
        _cursorRelease = release;
        LettingGo = Task.Run(async () =>
        {
            try { await Task.Delay(CursorKept, release.Token); }
            catch (OperationCanceledException) { return; }

            await _cursorGate.WaitAsync(CancellationToken.None);
            try
            {
                if (release.IsCancellationRequested) return;
                _cursor?.Dispose();
                _cursor = null;
            }
            finally { _cursorGate.Release(); }
        }, CancellationToken.None);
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

    /// <summary>
    /// Closes the file, waiting for a window read in flight to let go of it — it does within 32 rows of being cancelled — so the file is
    /// free once this returns.
    /// </summary>
    public void Dispose()
    {
        if (!_cursorGate.Wait(TimeSpan.FromSeconds(5))) return;
        try
        {
            _disposed = true;
            _cursorRelease?.Cancel();
            _cursor?.Dispose();
            _cursor = null;
        }
        finally { _cursorGate.Release(); }
    }

    /// <summary>An open reader over the data, and the index of the row it reads next.</summary>
    private sealed class RowCursor(StreamReader reader) : IDisposable
    {
        public StreamReader Reader { get; } = reader;

        public int Next { get; set; }

        public void Dispose() => Reader.Dispose();
    }
}
