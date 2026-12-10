namespace Nexaflow.Features.Images.Model;

/// <summary>
/// Ratings on their way into pictures' files. The latest asked for each picture is written once the reader pauses on it — pressing
/// 3 then 4 writes one rating, not two — one write at a time for a picture, off the UI thread. A write that fails is reported with
/// the rating its file still holds, so whoever shows the rating can put it back. Closing writes what is waiting at once rather than
/// dropping it.
/// </summary>
public sealed class RatingWrites(PictureRatings ratings, TimeSpan pause) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Waiting> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _closing = new();

    private readonly PictureFileWork _writes = new();

    /// <summary>A rating could not be written: the picture, and the rating its file still holds. Raised off the UI thread.</summary>
    public event Action<string, PictureRating>? Failed;

    /// <summary>The rating to write into <paramref name="path"/>'s file once the reader pauses on it.</summary>
    public void Ask(string path, PictureRating rating)
    {
        lock (_gate)
        {
            if (_waiting.TryGetValue(path, out var waiting))
            {
                waiting.Rating = rating;
                waiting.Asked++;
                return;
            }
            var first = new Waiting { Rating = rating };
            _waiting[path] = first;
            _writes.Start(() => WriteOnceSettledAsync(path, first));
        }
    }

    /// <summary>Whether a rating is still waiting to be written into <paramref name="path"/>'s file — what it says now is about to change.</summary>
    public bool IsWaiting(string path)
    {
        lock (_gate) return _waiting.ContainsKey(path);
    }

    /// <summary>Done once every rating asked for is in its file, or failed to go in — closing writes what is waiting at once.</summary>
    internal Task WrittenAsync() => _writes.SettledAsync();

    private async Task WriteOnceSettledAsync(string path, Waiting waiting)
    {
        while (true)
        {
            int asked;
            lock (_gate) asked = waiting.Asked;
            if (!_closing.IsCancellationRequested)
            {
                try { await Task.Delay(pause, _closing.Token); }
                catch (OperationCanceledException) { /* closing: write what is waiting now */ }
            }

            PictureRating rating;
            lock (_gate)
            {
                if (waiting.Asked != asked && !_closing.IsCancellationRequested) continue;   // asked again while waiting: wait again
                asked = waiting.Asked;
                rating = waiting.Rating;
            }

            try
            {
                await ratings.WriteAsync(path, rating);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                Failed?.Invoke(path, ratings.Read(path));
            }

            lock (_gate)
            {
                if (waiting.Asked == asked)
                {
                    _waiting.Remove(path);
                    return;
                }
            }
            // Asked again while it was being written: the newer rating goes in next.
        }
    }

    public void Dispose() => _closing.Cancel();

    private sealed class Waiting
    {
        public PictureRating Rating;
        public int Asked;
    }
}
