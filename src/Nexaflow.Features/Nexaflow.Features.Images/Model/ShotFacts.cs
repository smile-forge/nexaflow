using System.Collections.Concurrent;
using Nexaflow.Features.Images.Details;
using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Images.Model;

/// <summary>When and where a shot was taken, as its file says: the camera's clock and its GPS position, and the file's own date.</summary>
/// <param name="Taken">When the camera took it, by its clock; null where it does not say.</param>
/// <param name="Where">Where it was taken; null where the camera wrote no position.</param>
/// <param name="Modified">When its file was last written; null where that cannot be read.</param>
public sealed record ShotFacts(DateTime? Taken, GeoPosition? Where, DateTime? Modified)
{
    public static ShotFacts None { get; } = new(null, null, null);

    /// <summary>When it belongs on a timeline: when it was taken, else when its file was written.</summary>
    public DateTime? When => Taken ?? Modified;
}

/// <summary>
/// The shot facts of a viewer's set, each read by seeking to its file's EXIF block (<see cref="ExifLocator"/>) — a few kilobytes of
/// each — several side by side, and kept by path while the viewer is open, so the timeline, the map and the bursts read a file once
/// between them.
/// </summary>
public sealed class ShotFactsCache(IVirtualFileSystem files)
{
    private readonly ConcurrentDictionary<string, ShotFacts> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files read side by side: their reads are small, so more than the cores can be waiting on the disk at once.</summary>
    private static readonly int ReadsAtOnce = Math.Clamp(Environment.ProcessorCount, 2, 8);

    /// <summary><paramref name="path"/>'s facts, read once and kept.</summary>
    public async Task<ShotFacts> ReadAsync(string path, CancellationToken ct)
    {
        if (_known.TryGetValue(path, out var known)) return known;
        var read = await ReadFreshAsync(path, ct).ConfigureAwait(false);
        _known[path] = read;
        return read;
    }

    /// <summary>The facts of each of <paramref name="paths"/>, in their order; read off the calling thread.</summary>
    public async Task<IReadOnlyList<ShotFacts>> ReadAllAsync(IReadOnlyList<string> paths, CancellationToken ct)
    {
        var facts = new ShotFacts[paths.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, paths.Count), new ParallelOptions { MaxDegreeOfParallelism = ReadsAtOnce, CancellationToken = ct },
            async (i, token) => facts[i] = await ReadAsync(paths[i], token).ConfigureAwait(false)).ConfigureAwait(false);
        return facts;
    }

    private async Task<ShotFacts> ReadFreshAsync(string path, CancellationToken ct)
    {
        DateTime? modified = null;
        try
        {
            modified = (await files.GetEntryAsync(path, ct).ConfigureAwait(false))?.Modified;
            await using var stream = await files.OpenReadAsync(path, ReadIntent.Random, ct).ConfigureAwait(false);
            var seekable = stream.CanSeek ? stream : await Buffered(stream, ct).ConfigureAwait(false);
            var camera = ExifFacts.Read(ExifLocator.Find(seekable));
            return new ShotFacts(camera.Taken, camera.Location, modified);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException)
        {
            return new ShotFacts(null, null, modified);
        }
    }

    /// <summary>A stream that cannot seek — an entry of an archive — read into memory so its structure can be walked.</summary>
    private static async Task<Stream> Buffered(Stream stream, CancellationToken ct)
    {
        var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct).ConfigureAwait(false);
        copy.Position = 0;
        return copy;
    }
}
