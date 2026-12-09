using System.Runtime.CompilerServices;

namespace Nexaflow.FilePane;

/// <summary>
/// A place that is a set of rows its host gathers — a search's hits — rather than a folder anything holds. A pane started at it lists
/// the rows as the host has them, in the host's order, and reads them again in place whenever the host changes the set, so the rows
/// on screen, the selection and the place scrolled to stand. Opening a row, and every other place, is the runtime's.
/// </summary>
public sealed class FilePaneRowSet : IFilePaneSource
{
    /// <summary>What every row set's path begins with: no file system names a path so.</summary>
    public const string Scheme = "rows:";

    private readonly IFilePaneSource _files;
    private readonly List<FilePaneItem> _rows = [];
    private readonly List<Action<FilePaneChange>> _watchers = [];

    /// <param name="files">The runtime's file systems, which open a row and list every place that is not this one.</param>
    /// <param name="label">What the place is called — the search it answers.</param>
    /// <param name="fields">The host's columns on its rows: where each is, how sure the host is of it.</param>
    public FilePaneRowSet(IFilePaneSource files, string label, IReadOnlyList<FilePaneField> fields)
    {
        _files = files;
        Label  = label;
        Root   = new FilePaneFolder { Path = Scheme + Guid.NewGuid().ToString("N"), Fields = fields };
    }

    /// <summary>What the place is called, as its one crumb says.</summary>
    public string Label { get; set; }

    /// <summary>The place itself, which a pane is started at.</summary>
    public FilePaneFolder Root { get; }

    /// <summary>The rows, in the host's order.</summary>
    public IReadOnlyList<FilePaneItem> Rows
    {
        get
        {
            lock (_rows) return [.. _rows];
        }
    }

    /// <summary>The set becomes <paramref name="rows"/>, in their order.</summary>
    public void Replace(IEnumerable<FilePaneItem> rows) => Change(list =>
    {
        list.Clear();
        list.AddRange(rows);
    });

    /// <summary><paramref name="rows"/> join the set, after the rows it holds.</summary>
    public void Add(IEnumerable<FilePaneItem> rows) => Change(list => list.AddRange(rows));

    /// <summary><paramref name="rows"/> leave the set.</summary>
    public void Remove(IEnumerable<FilePaneItem> rows)
    {
        var gone = rows.ToHashSet();
        Change(list => list.RemoveAll(gone.Contains));
    }

    private void Change(Action<List<FilePaneItem>> change)
    {
        lock (_rows) change(_rows);
        foreach (var changed in _watchers.ToList()) changed(FilePaneChange.All);
    }

    private bool IsSet(string path) => string.Equals(path, Root.Path, StringComparison.Ordinal);

    public FilePaneHome? Home => _files.Home;

    public ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct)
        => IsSet(path) ? ValueTask.FromResult<FilePaneFolder?>(Root) : _files.OpenFolderAsync(path, ct);

    public async IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, [EnumeratorCancellation] CancellationToken ct)
    {
        if (!IsSet(folder.Path))
        {
            await foreach (var item in _files.ListAsync(folder, read, ct)) yield return item;
            yield break;
        }

        foreach (var row in Rows)
        {
            ct.ThrowIfCancellationRequested();
            yield return row;
        }
    }

    public Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct)
        => IsSet(path) ? Task.FromResult<IReadOnlyList<FilePaneItem>>([]) : _files.ChildFoldersAsync(path, ct);

    public ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct)
        => IsSet(path) ? ValueTask.FromResult(false) : _files.HasChildFoldersAsync(path, ct);

    /// <summary>The set has nothing above it; a pane started at it stays there.</summary>
    public string? ParentOf(string path) => IsSet(path) ? null : _files.ParentOf(path);

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => IsSet(path) ? [new FilePaneCrumb(Label, path)] : _files.CrumbsOf(path);

    /// <summary>A row is within the set; anything else is as the runtime says.</summary>
    public bool IsWithin(string path, string folder)
    {
        if (!IsSet(folder)) return _files.IsWithin(path, folder);
        return IsSet(path) || Rows.Any(row => string.Equals(row.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The set is watched by its host's changes to it.</summary>
    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed)
    {
        if (!IsSet(folder.Path)) return _files.Watch(folder, changed);
        _watchers.Add(changed);
        return new Unwatch(() => _watchers.Remove(changed));
    }

    public ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct) => _files.OpenAsync(item, ct);

    private sealed class Unwatch(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}
