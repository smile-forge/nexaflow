using System.Collections.Concurrent;
using Nexaflow.Features.Images.Editing;

namespace Nexaflow.Features.Images.Model;

/// <summary>
/// The bursts of a viewer's set, found from what each shot's file says and how it looks, and what was read kept by path — so the
/// set grown, narrowed or reordered finds them again without reading a file twice. Every shot's capture time is read, the cheap
/// part; only shots with a neighbour taken close enough to share a burst are decoded and looked at.
/// </summary>
public sealed class ShotLooks(ImageEditingServices editing)
{
    private readonly ConcurrentDictionary<string, DateTime?> _taken = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ShotLook?> _looks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files read side by side: enough to keep the disk and the cores busy, not so many the viewer stutters.</summary>
    private static readonly int ReadsAtOnce = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>The bursts among <paramref name="paths"/>, in their order; read off the calling thread.</summary>
    public async Task<IReadOnlyList<Burst>> FindBurstsAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var taken = new DateTime?[paths.Count];
        await Each(Enumerable.Range(0, paths.Count), async (i, token) =>
        {
            if (!_taken.TryGetValue(paths[i], out var when))
                _taken[paths[i]] = when = await ShotLook.TakenAsync(editing, paths[i], token).ConfigureAwait(false);
            taken[i] = when;
        }, ct).ConfigureAwait(false);

        var near = BurstFinder.Neighboured(taken);
        var shots = new ShotLook?[paths.Count];
        await Each(Enumerable.Range(0, paths.Count).Where(i => near[i]), async (i, token) =>
        {
            if (!_looks.TryGetValue(paths[i], out var look))
                _looks[paths[i]] = look = await ShotLook.ReadAsync(editing, paths[i], taken[i]!.Value, token).ConfigureAwait(false);
            shots[i] = look;
        }, ct).ConfigureAwait(false);

        return BurstFinder.Find(shots);
    }

    private static Task Each(IEnumerable<int> indices, Func<int, CancellationToken, ValueTask> read, CancellationToken ct)
        => Parallel.ForEachAsync(indices, new ParallelOptions { MaxDegreeOfParallelism = ReadsAtOnce, CancellationToken = ct }, read);
}
