namespace Nexaflow.Features.Images.Model;

/// <summary>
/// The work a viewer has under way on its pictures' files off the UI thread — a picture decoded, a rating read or written, a folder
/// walked — each piece started through it, so that once the viewer is closed and has called that work off, <see cref="SettledAsync"/>
/// says when the last piece has let its files go, and they can be moved or deleted.
/// </summary>
internal sealed class PictureFileWork
{
    private readonly Lock _gate = new();
    private readonly HashSet<Task> _underway = [];

    /// <summary>Runs <paramref name="work"/> off the UI thread, as a piece of the work under way.</summary>
    public Task Start(Func<Task> work, CancellationToken ct = default) => Follow(Task.Run(work, ct));

    /// <inheritdoc cref="Start(Func{Task}, CancellationToken)"/>
    public Task Start(Action work, CancellationToken ct = default) => Follow(Task.Run(work, ct));

    /// <summary>Work started elsewhere — a comparison pane's, say — counted as under way here until it is done; handed back.</summary>
    public Task Follow(Task work)
    {
        lock (_gate) _underway.Add(work);
        _ = work.ContinueWith(done => { lock (_gate) _underway.Remove(done); },
                              CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return work;
    }

    /// <summary>Done once nothing is under way — what a piece starts before it ends counted too — however each piece ended.</summary>
    public async Task SettledAsync()
    {
        while (true)
        {
            Task[] underway;
            lock (_gate) underway = [.. _underway.Where(work => !work.IsCompleted)];
            if (underway.Length == 0) return;
            await Task.WhenAll(underway).ContinueWith(static _ => { }, TaskScheduler.Default).ConfigureAwait(false);
        }
    }
}
