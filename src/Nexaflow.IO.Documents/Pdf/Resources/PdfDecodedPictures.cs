using Nexaflow.Markdown.Pdf;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>A picture as it is asked for: by the words naming it, or, written into a page's content, by its dictionary, data and colour space.</summary>
/// <param name="Written">The picture's name as written — <c>12 0 R</c> — or an inline picture's dictionary.</param>
/// <param name="Data">An inline picture's data as written; null for one a page names.</param>
/// <param name="Space">The page's colour space an inline picture's <c>/CS</c> names; null where it names none.</param>
internal readonly record struct PdfPictureKey(string Written, string? Data, string? Space);

/// <summary>
/// A document's pictures, decoded in the background and kept within a budget of bytes, the least lately drawn let go first. A
/// picture asked for and not yet decoded is answered null and decoded once, however often it is asked for meanwhile;
/// <see cref="Decoded"/> is raised when it is ready. One that cannot be decoded is not tried again.
/// <para>
/// A picture decoded is kept, whatever the budget, until a drawing begun after it arrived asks for it: it was decoded because a drawing
/// lacked it, and that drawing is drawn again once its pictures arrive — so a page whose pictures together outgrow the budget still
/// finds every one of them, rather than each arriving picture letting go of the one before; and a page that draws a picture twice,
/// and has it arrive between the two, has not let go of it by drawing it the second time.
/// </para>
/// </summary>
internal sealed class PdfDecodedPictures(long budget)
{
    private readonly Lock _keeping = new();
    /// <summary>The pictures kept, each with how many had arrived once it had (<see cref="Arrived"/>).</summary>
    private readonly Dictionary<PdfPictureKey, LinkedListNode<(PdfPictureKey Key, PdfRaster Raster, long Arrival)>> _kept = [];
    private readonly LinkedList<(PdfPictureKey Key, PdfRaster Raster, long Arrival)> _recent = new();
    private readonly HashSet<PdfPictureKey> _decoding = [];
    private readonly HashSet<PdfPictureKey> _failed = [];

    /// <summary>
    /// Pictures decoded and not yet asked for by a drawing begun after they arrived: kept whatever the budget, for the drawing that is
    /// waiting on them.
    /// </summary>
    private readonly HashSet<PdfPictureKey> _awaited = [];
    private long _bytes;
    private long _arrived;

    /// <summary>Completed, and let go, once nothing is being decoded; made when something waits for that.</summary>
    private TaskCompletionSource? _settled;

    /// <summary>Raised, on the thread that decoded it, when a picture asked for is ready.</summary>
    public event EventHandler? Decoded;

    /// <summary>How many pictures have been decoded, each counted before <see cref="Decoded"/> is raised for it.</summary>
    public long Arrived
    {
        get
        {
            lock (_keeping) return _arrived;
        }
    }

    /// <summary>Completes once no picture asked for is being decoded: each decoded, or found undecodable.</summary>
    public Task SettledAsync(CancellationToken ct)
    {
        lock (_keeping)
        {
            if (_decoding.Count == 0) return Task.CompletedTask;

            _settled ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _settled.Task.WaitAsync(ct);
        }
    }

    /// <summary>
    /// The picture <paramref name="key"/> names if it is decoded; otherwise null, and — unless it is being decoded already, or could
    /// not be — <paramref name="decode"/> set to decode it in the background. Asked by a drawing begun once <paramref name="begun"/>
    /// pictures had arrived, a picture that arrived since is still kept for the drawing it arrived for.
    /// </summary>
    public PdfRaster? Kept<TState>(PdfPictureKey key, long begun, Func<PdfPictureKey, TState, PdfRaster?> decode, TState state)
    {
        lock (_keeping)
        {
            if (_kept.TryGetValue(key, out var node))
            {
                _recent.Remove(node);
                _recent.AddFirst(node);
                if (node.Value.Arrival <= begun) _awaited.Remove(key);
                return node.Value.Raster;
            }

            if (_failed.Contains(key) || !_decoding.Add(key)) return null;
        }

        _ = Task.Run(() => Decode(key, decode, state));
        return null;
    }

    private void Decode<TState>(PdfPictureKey key, Func<PdfPictureKey, TState, PdfRaster?> decode, TState state)
    {
        PdfRaster? raster;
        try
        {
            raster = decode(key, state);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            raster = null;
        }

        TaskCompletionSource? settled;
        lock (_keeping)
        {
            _decoding.Remove(key);
            if (raster is null)
            {
                _failed.Add(key);
            }
            else
            {
                _kept[key] = _recent.AddFirst((key, raster, ++_arrived));
                _awaited.Add(key);
                _bytes += raster.Pixels.Bytes.Length;

                // What has been drawn since it was decoded goes, least lately drawn first; what is still awaited stays, however large.
                for (var oldest = _recent.Last; _bytes > budget && oldest is not null;)
                {
                    var newer = oldest.Previous;
                    if (!_awaited.Contains(oldest.Value.Key))
                    {
                        _recent.Remove(oldest);
                        _kept.Remove(oldest.Value.Key);
                        _bytes -= oldest.Value.Raster.Pixels.Bytes.Length;
                    }

                    oldest = newer;
                }
            }

            settled = _decoding.Count == 0 ? _settled : null;
            if (settled is not null) _settled = null;
        }

        if (raster is not null) Decoded?.Invoke(this, EventArgs.Empty);
        settled?.TrySetResult();
    }

    /// <summary>Lets go of every picture kept, and of what could not be decoded: what they were read from reads otherwise now.</summary>
    public void Clear()
    {
        lock (_keeping)
        {
            _kept.Clear();
            _recent.Clear();
            _failed.Clear();
            _awaited.Clear();
            _bytes = 0;
        }
    }
}
