using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Hdf5;
using Nexaflow.IO.Hdf5.Projection;

namespace Nexaflow.Features.Hdf5.Models;

/// <summary>
/// An HDF5 file open for the viewer: the reader a lease on the open-file cache holds, and what the page asks of it — a page of a
/// group's members, an object's attributes, the object a path means — each answered off the UI thread. A file on this disk is opened
/// by its path, so the tabs on it share one reader; anywhere else, inside an archive or on a location, it is read through the
/// runtime's file system. What the reader refuses comes back as it threw it, for the page to say.
/// </summary>
public sealed class Hdf5FileModel : IDisposable
{
    private readonly Hdf5Lease _lease;

    private Hdf5FileModel(Hdf5Lease lease) => _lease = lease;

    /// <summary>The reader: every member is safe to call from any thread.</summary>
    public IHdf5Source Source => _lease.Source;

    /// <summary>The root group.</summary>
    public Hdf5Object Root => Source.Root;

    /// <summary>Opens <paramref name="path"/>, from this disk or through <paramref name="vfs"/>.</summary>
    public static async Task<Hdf5FileModel> OpenAsync(string path, IVirtualFileSystem vfs, Hdf5SourceCache cache, CancellationToken ct)
    {
        var lease = await Task.Run(async () => vfs.ResolveOnDisk(path) is { } real
            ? cache.Acquire(real)
            : cache.Acquire(await vfs.OpenReadAsync(path, ReadIntent.Random, ct).ConfigureAwait(false)), ct).ConfigureAwait(false);
        return new Hdf5FileModel(lease);
    }

    /// <summary>Up to <paramref name="take"/> members of a group after skipping <paramref name="skip"/>, in the order the file stores them.</summary>
    public Task<Hdf5Listing> ListAsync(string group, int skip, int take, CancellationToken ct) =>
        Task.Run(() => Source.ListChildren(group, skip, take, ct), ct);

    /// <summary>Every attribute of the object at <paramref name="path"/>, each read up to its preview limit.</summary>
    public Task<IReadOnlyList<Hdf5Attribute>> AttributesAsync(string path, CancellationToken ct) =>
        Task.Run(() => Source.Attributes(path, ct), ct);

    /// <summary>The object at <paramref name="path"/>, as <see cref="Resolve"/> reads it, with its attributes; null when there is none.</summary>
    public Task<(Hdf5Object? Object, IReadOnlyList<Hdf5Attribute> Attributes)> DescribeAsync(string path, CancellationToken ct) =>
        Task.Run(() =>
        {
            var target = Source.Stat(Resolve(path));
            return (target, target is null ? (IReadOnlyList<Hdf5Attribute>)[] : Source.Attributes(target.Path, ct));
        }, ct);

    /// <summary>The path of the object <paramref name="path"/> means, read off the UI thread.</summary>
    public Task<string> ResolveAsync(string path, CancellationToken ct) => Task.Run(() => Resolve(path), ct);

    /// <summary>
    /// The object a path means: itself when it exists, else the dataset whose projected file it names (<c>/g/data.npy</c>, the name a
    /// dataset has when the file is browsed as a folder). A path to nothing is returned as it is, normalized.
    /// </summary>
    public string Resolve(string path)
    {
        var p = Hdf5Path.Normalize(path);
        if (Source.Stat(p) is not null) return p;
        return Hdf5Projection.DatasetPathOf(p, out _) is { } dataset && Source.Stat(dataset) is { Kind: Hdf5ObjectKind.Dataset }
            ? dataset
            : p;
    }

    public void Dispose() => _lease.Dispose();
}
