namespace Nexaflow.FilePane;

/// <summary>
/// What a pane reads through: where it stands when it has nowhere else to be, what a place is and holds, the way up and down,
/// and how a folder is kept up with. The shell makes one for each pane from the file-system providers the features publish,
/// each answering for the places it owns; the pane reads nothing itself, so one pane lists This PC, a disk, an archive, a WSL
/// distro or a phone alike.
/// </summary>
public interface IFilePaneSource
{
    /// <summary>Where a pane with nowhere else to be stands — This PC — or null where nothing offers one.</summary>
    FilePaneHome? Home { get; }

    /// <summary>
    /// What <paramref name="path"/> is as a place the pane can open — a folder, an archive browsed as one, a place inside one, or
    /// <see cref="Home"/> — or null when it is none: a file, gone, unreadable. A round trip on a remote place.
    /// </summary>
    ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct);

    /// <summary>
    /// The rows <paramref name="folder"/> holds, as its owner lists them, read off the caller's thread. A listing that stops part
    /// way — gone, access denied, a dropped connection — throws there, and the rows already given stand.
    /// </summary>
    IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, CancellationToken ct);

    /// <summary>The folders directly inside <paramref name="path"/>, sorted as the tree shows them; none where it cannot be read.
    /// Read off the caller's thread.</summary>
    Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct);

    /// <summary>Whether <paramref name="path"/> holds any folder — whether its node in the tree gets an expander.</summary>
    ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct);

    /// <summary>The folder above <paramref name="path"/>, or null at the top of its place, from where the pane goes home.</summary>
    string? ParentOf(string path);

    /// <summary>The way down to <paramref name="path"/> from the top of its place, a crumb a step.</summary>
    IReadOnlyList<FilePaneCrumb> CrumbsOf(string path);

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies inside it, its names compared as its place
    /// compares them.</summary>
    bool IsWithin(string path, string folder);

    /// <summary>
    /// Keeps up with <paramref name="folder"/> while the returned watch is held: <paramref name="changed"/> is called on the
    /// pane's thread whenever what it holds changed. Null where it cannot be watched — inside an archive, on a place that
    /// cannot say.
    /// </summary>
    IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed);

    /// <summary>What opening <paramref name="item"/> comes to — browsing into it (an archive that expands in place), or its owner
    /// opening it as it opens such things.</summary>
    ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct);
}

/// <summary>What a pane asks of the thread it lives on and the shell around it — never of the toolkit drawing it.</summary>
public interface IFilePaneHost
{
    /// <summary>A delay on the pane's thread: <paramref name="elapsed"/> runs there once it is up, unless stopped first.</summary>
    IFilePaneDelay CreateDelay(TimeSpan after, Action elapsed);

    /// <summary>Why <paramref name="path"/> is not to be read now — another part of the app is changing it — or null.</summary>
    string? BusyMessageOf(string path);

    /// <summary>Raised on the pane's thread when a place being changed elsewhere starts or stops being so.</summary>
    event Action? BusyChanged;

    /// <summary>Tells the person what went wrong, without stopping them.</summary>
    void ShowError(string message);

    /// <summary>Times what follows until the result is disposed, where timing is being kept; null where it is not.</summary>
    IDisposable? Measure(string name);

    /// <summary>Notes a measured value beside the timings, where they are being kept.</summary>
    void Note(string name, string value);
}

/// <summary>A delay on the pane's thread, made by <see cref="IFilePaneHost.CreateDelay"/>.</summary>
public interface IFilePaneDelay : IDisposable
{
    bool IsRunning { get; }
    void Restart();
    void Stop();
}
