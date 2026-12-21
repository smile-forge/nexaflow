using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Nexaflow.Localization;

namespace Nexaflow.FilePane;

/// <summary>
/// Moving a pane about: browsing to a place — a folder, an archive or a place inside one, home — up and back; the trail the
/// breadcrumb shows, and the folder tree that follows each move, with home's places settled as their owners hear back.
/// </summary>
public sealed class FilePaneNavigation : INotifyPropertyChanged
{
    private readonly FilePaneLocation _location;
    private readonly FilePaneListing _listing;
    private readonly IFilePaneSource _source;
    private readonly IFilePaneHost _host;

    public FilePaneNavigation(FilePaneLocation location, FilePaneListing listing, IFilePaneSource source, IFilePaneHost host)
    {
        _location = location;
        _listing  = listing;
        _source   = source;
        _host     = host;

        // Home's tree follows the places its listing holds — a phone plugged in, a distro started — as they come and go.
        _listing.Entries.CollectionChanged += OnEntriesChanged;
    }

    /// <summary>The folder tree: a rooted pane's root folder, or home with its places.</summary>
    public ObservableCollection<FilePaneTreeNode> TreeRoots { get; } = [];

    private FilePaneTreeNode? _selectedTreeNode;

    /// <summary>
    /// The tree's selected node: the place open, or the one picked in the tree on the way to opening it. One for the whole tree
    /// rather than a flag on each node, because the tree draws rows only for what is on screen — a folder deep in a big one has no
    /// row to carry a flag, and is selected all the same.
    /// </summary>
    public FilePaneTreeNode? SelectedTreeNode
    {
        get => _selectedTreeNode;
        set
        {
            if (ReferenceEquals(_selectedTreeNode, value)) return;
            _selectedTreeNode = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedTreeNode)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised whenever the place open changes, with the trail down to it — each crumb the path a click browses to.</summary>
    public event Action<IReadOnlyList<FilePaneCrumb>>? NavigationChanged;

    /// <summary>Raised once the pane has arrived somewhere, or read where it is again: whatever was selected there is gone.</summary>
    public event Action? Arrived;

    /// <summary>
    /// The place the pane stands in read again where it stands — a refresh. No arrival: what was chosen in it stays chosen, wherever it
    /// still is, and what the place offers is owed again.
    /// </summary>
    public event Action? ReadInPlace;

    /// <summary>The newest browse, done once the place is open and its listing on the way.</summary>
    public Task Browsing { get; private set; } = Task.CompletedTask;

    private bool _navigating;
    private bool _refreshing;

    /// <summary>The newest browse; an older one still asking whether its place is one is dropped when it answers.</summary>
    private int _browseTicket;

    // ── Where a pane starts ───────────────────────────────────────────────────

    /// <summary>Starts the pane at <paramref name="folder"/>, with the tree rooted there.</summary>
    public Task StartAt(string folder)
    {
        _location.RootPath = folder;
        BuildDirectoryTree(folder);
        return BrowseToAsync(folder);
    }

    /// <summary>Starts the pane at home, with home at the root of its tree; nowhere where the source offers no home.</summary>
    public Task StartAtHome() => GoHomeAsync();

    // ── Browsing ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Opens <paramref name="path"/> in the list and the tree: a folder, an archive browsable as one, a place inside one, or
    /// home. The source is asked first — a round trip on a remote place — so a browse that a newer one overtakes while it waits
    /// is dropped, and a path that is no place to open leaves the pane where it was.
    /// </summary>
    public Task BrowseToAsync(string path) => Browsing = BrowseAsync(path, revealInTree: true);

    /// <summary>Goes home, with home at the root of the tree; stays put where the source offers no home.</summary>
    public Task GoHomeAsync() => _source.Home is { } home ? BrowseToAsync(home.Path) : Task.CompletedTask;

    /// <param name="revealInTree">Whether the tree is walked down to the place, opening each level to it — not for a place picked in the
    /// tree, which is in view already and opened or shut as the person left it.</param>
    private async Task BrowseAsync(string path, bool revealInTree)
    {
        if (_navigating) return;
        var ticket = ++_browseTicket;

        FilePaneFolder? folder;
        try { folder = await _source.OpenFolderAsync(path, CancellationToken.None); }
        catch (IOException) { return; }
        if (folder is null || ticket != _browseTicket || _navigating) return;

        _navigating = true;
        try
        {
            // Home roots the tree at itself; so does going there from a pane rooted at a folder.
            if (folder.IsHome)
            {
                _location.RootPath = string.Empty;
                if (HomeNode is null) BuildHomeTree(folder);
            }

            _location.Folder = folder;
            _listing.ResetSortAndFilter();
            _listing.ReadFolder(FilePaneRead.Browse);
            if (folder.IsHome) SelectHomeNode();
            else if (revealInTree) _ = ExpandToPathAsync(folder.Path);   // the tree follows as each level's folders are read
            FireNavigationChanged(folder);
        }
        finally
        {
            _navigating = false;
        }

        // Arriving with nothing selected offers what the place itself offers — "New" among it — at once.
        Arrived?.Invoke();
    }

    public void NavigateUp()
    {
        if (_location.IsHome || _location.Folder is null) return;
        // The source says what is above: inside a mount the chain runs up to the mount's root and then home, never out into
        // the real folder the mount maps onto.
        if (_source.ParentOf(_location.CurrentPath) is { } parent) _ = BrowseToAsync(parent);
        else _ = GoHomeAsync();
    }

    /// <summary>
    /// The folders beside <paramref name="path"/>, itself among them, that the pane shows: those of the folder above it, or home's
    /// places at the top of its own. Read off the pane's thread; none where they cannot be read.
    /// </summary>
    public async Task<IReadOnlyList<FilePaneItem>> PlacesBesideAsync(string path, CancellationToken ct)
    {
        var beside = new List<FilePaneItem>();
        if (_source.ParentOf(path) is { } parent)
        {
            beside.AddRange(await _source.ChildFoldersAsync(parent, ct));
        }
        else if (_source.Home is { } home && await _source.OpenFolderAsync(home.Path, ct) is { } places)
        {
            // Listed rather than taken from the tree: a pane rooted at a folder has never been home. What home knows of a place is kept.
            await foreach (var place in _source.ListAsync(places, FilePaneRead.Changed, ct)) beside.Add(place);
        }
        return [.. beside.Where(_listing.Showing.Shows)];
    }

    /// <summary>Reads where the pane is again — the list and the tree — keeping the tree's expanded state.</summary>
    public void Refresh()
    {
        if (_location.Folder is null) return;
        _refreshing = true;
        try
        {
            if (!_location.IsHome) _ = RefreshTreeAsync(_location.CurrentPath);
            _listing.ReadFolder(FilePaneRead.Refresh);
            ReadInPlace?.Invoke();
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>
    /// Opens a row: a folder or a place is browsed into; anything else is its owner's to open — an archive that expands in place
    /// comes back to be browsed, a document opens as its owner opens such things.
    /// </summary>
    public async Task OpenAsync(FilePaneItem item)
    {
        // An outline opens a folder where it stands, and stays at its root.
        if (_listing.IsOutline && item.IsFolder && item.Place is null) { await _listing.ToggleAsync(item); return; }
        if (item.IsFolder || item.Place is not null) { await BrowseToAsync(item.Path); return; }

        FilePaneOpening opening;
        try { opening = await _source.OpenAsync(item, CancellationToken.None); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { opening = new FilePaneOpening.Failed(ex.Message); }

        switch (opening)
        {
            case FilePaneOpening.Browse browse:
                await BrowseToAsync(browse.Path);
                break;
            case FilePaneOpening.Opened { ChangedPlace: true }:
                Refresh();
                break;
            case FilePaneOpening.Failed failed:
                // Opening is the most-used thing a pane does, so whatever went wrong is said naming the file.
                _host.ShowError(Str.Format("FilePane.Open.FailedFormat", item.ShownName, failed.Message));
                break;
        }
    }

    /// <summary>
    /// The nearest place above <paramref name="path"/> that can still be opened, or null if none can (the pane then goes home).
    /// Used to re-home a pane after its place is deleted. Assumes <paramref name="path"/> itself is already gone.
    /// </summary>
    public async Task<string?> NearestExistingAncestorAsync(string path)
    {
        for (var ancestor = _source.ParentOf(path); ancestor is not null; ancestor = _source.ParentOf(ancestor))
        {
            try
            {
                if (await _source.OpenFolderAsync(ancestor, CancellationToken.None) is not null) return ancestor;
            }
            catch (IOException) { /* this one cannot say; ask its parent */ }
        }
        return null;
    }

    /// <summary>
    /// A change to the place open has finished — a worktree deleted, say: it is looked at again. Gone, the pane moves to the
    /// nearest place still there, or home, so the person is not stranded; still there, it is read again. A person who browsed
    /// elsewhere meanwhile is left where they went.
    /// </summary>
    /// <returns>True when the place is still there and was read again — the change may have changed what applies to it.</returns>
    public async Task<bool> ReEvaluateAfterMutationAsync()
    {
        var path = _location.CurrentPath;
        if (string.IsNullOrEmpty(path) || _location.IsHome) return false;

        bool gone;
        try { gone = await _source.OpenFolderAsync(path, CancellationToken.None) is null; }
        catch (IOException) { gone = true; }
        if (_location.CurrentPath != path) return false;

        if (gone)
        {
            if (await NearestExistingAncestorAsync(path) is { } ancestor) await BrowseToAsync(ancestor);
            else await GoHomeAsync();
            return false;
        }

        Refresh();
        return true;
    }

    /// <summary>
    /// The trail down to <paramref name="folder"/>, raised as <see cref="NavigationChanged"/>: home's one crumb at home; from
    /// home, home then the place's own trail; in a pane rooted at a folder, the trail from that folder down.
    /// </summary>
    private void FireNavigationChanged(FilePaneFolder folder)
    {
        var crumbs = new List<FilePaneCrumb>();
        var home   = _source.Home;

        if (folder.IsHome)
        {
            if (home is not null) crumbs.Add(new FilePaneCrumb(home.Label, home.Path));
        }
        else
        {
            var trail = _source.CrumbsOf(folder.Path);
            var root  = _location.RootPath;
            var from  = 0;
            if (!string.IsNullOrEmpty(root))
            {
                for (var i = 0; i < trail.Count; i++)
                    if (string.Equals(trail[i].Path, root, folder.NameComparison)) { from = i; break; }
            }
            else if (home is not null)
            {
                crumbs.Add(new FilePaneCrumb(home.Label, home.Path));
            }
            for (var i = from; i < trail.Count; i++) crumbs.Add(trail[i]);
        }

        NavigationChanged?.Invoke(crumbs);
    }

    // ── The tree ──────────────────────────────────────────────────────────────

    private FilePaneTreeNode? HomeNode => TreeRoots.FirstOrDefault(n => n.Kind == FilePaneNodeKind.Home);

    private void BuildDirectoryTree(string rootPath)
    {
        TreeRoots.Clear();
        var label = _source.CrumbsOf(rootPath) is { Count: > 0 } trail ? trail[^1].Label : rootPath;
        TreeRoots.Add(new FilePaneTreeNode(label, rootPath, _source, _listing.Showing) { IsExpanded = true });
    }

    private void BuildHomeTree(FilePaneFolder home)
    {
        TreeRoots.Clear();
        var label = _source.Home?.Label ?? home.Path;
        var node  = FilePaneTreeNode.ForHome(new FilePaneHome(label, home.Path), _source, _listing.Showing);
        node.IsExpanded = true;
        TreeRoots.Add(node);
    }

    private void SelectHomeNode() => SelectedTreeNode = HomeNode;

    /// <summary>Home's places changed — its listing read, a place come or gone: its node's children follow, each kept where it
    /// stood so what was opened under it stays open.</summary>
    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_location.IsHome || HomeNode is not { } home) return;
        // Home emptied for a fresh reading: its places come back in one batch, and the nodes wait for them, so what was opened
        // under a place stays open.
        if (_listing.Entries.Count == 0 && _listing.IsLoadingEntries) return;

        var names = StringComparer.FromComparison(_location.Folder!.NameComparison);
        var kept  = home.Children.Where(c => c.Kind == FilePaneNodeKind.Place).ToDictionary(c => c.Path, names);
        var nodes = new List<FilePaneTreeNode>(_listing.Entries.Count);
        foreach (var place in _listing.Entries)
        {
            if (place.Place is null) continue;
            if (kept.TryGetValue(place.Path, out var node)) node.Rebind(place);
            else node = FilePaneTreeNode.ForPlace(place, _source, _listing.Showing);
            nodes.Add(node);
        }

        if (nodes.Count == home.Children.Count && nodes.Zip(home.Children).All(pair => ReferenceEquals(pair.First, pair.Second))) return;
        home.Children.ReplaceAll(nodes);
    }

    /// <summary>
    /// Re-roots the tree at the place open, so the pane starts fresh from where the person has gone — what pinning it to the
    /// ribbon keeps.
    /// </summary>
    public void ResetRootToCurrentPath()
    {
        if (_location.IsHome || string.IsNullOrEmpty(_location.CurrentPath)) return;
        _location.RootPath = _location.CurrentPath;
        BuildDirectoryTree(_location.CurrentPath);
        SelectedTreeNode = TreeRoots.FirstOrDefault();
    }

    /// <summary>
    /// The person picked <paramref name="node"/> in the tree: it is the tree's selection, and the pane goes there — or, picked while
    /// it is the place open already, reads it again. The tree tells only the person's picks, never the selection the pane itself
    /// makes, so nothing here has to tell an echo from a pick.
    /// </summary>
    public void OnTreeNodeSelected(FilePaneTreeNode node)
    {
        // Not while a browse or a refresh is under way: the selection is theirs to settle.
        if (_navigating || _refreshing) return;
        SelectedTreeNode = node;

        // A pick of the place already open means "read this again" — the cheap path.
        if (string.Equals(_location.CurrentPath, node.Path, NameComparison) && _location.Folder is not null)
        {
            Refresh();
            return;
        }

        Browsing = BrowseAsync(node.Path, revealInTree: false);
    }

    private StringComparison NameComparison => _location.Folder?.NameComparison ?? StringComparison.OrdinalIgnoreCase;

    /// <summary>The newest walk to a path in the tree; an older one still reading its way down gives up.</summary>
    private int _expandTicket;

    /// <summary>
    /// Selects <paramref name="path"/>'s node in the tree, expanding each level on the way down. Each level's folders are read
    /// before the walk goes into them — a round trip on a remote place — and a newer walk overtakes this one.
    /// </summary>
    public async Task ExpandToPathAsync(string path)
    {
        var ticket = ++_expandTicket;
        // Walk the roots, opening each level on the way to path; the place is selected once the walk reaches it.
        foreach (var root in TreeRoots.ToList())
            if (await TryExpandToAsync(root, path, ticket)) return;
        // A path the tree cannot reach leaves nothing selected.
        if (ticket == _expandTicket) SelectedTreeNode = null;
    }

    /// <summary>Every expanded node read again, then the place open selected — what a refresh does to the tree.</summary>
    private async Task RefreshTreeAsync(string path)
    {
        foreach (var root in TreeRoots.ToList())
            await RefreshExpandedNodeAsync(root);
        if (string.Equals(_location.CurrentPath, path, NameComparison))
            await ExpandToPathAsync(path);
    }

    /// <summary>
    /// Brings an expanded node's children in line with its folder: those no longer there go, new ones are put in their sorted
    /// place. Depth-first, so deeper expansions are brought in line before their parents, keeping every surviving node's
    /// expanded state.
    /// </summary>
    private async Task RefreshExpandedNodeAsync(FilePaneTreeNode node)
    {
        foreach (var child in node.Children.ToList())
            await RefreshExpandedNodeAsync(child);

        // Home's places are its listing's, and a node never read has nothing to bring in line.
        if (node.Kind == FilePaneNodeKind.Home || !node.ChildrenLoaded) return;

        var names    = StringComparer.FromComparison(NameComparison);
        var folders  = (await node.Source.ChildFoldersAsync(node.Path, CancellationToken.None)).Where(node.Showing.Shows).ToList();
        var current  = new HashSet<string>(folders.Select(f => f.Path), names);

        for (var i = node.Children.Count - 1; i >= 0; i--)
            if (!current.Contains(node.Children[i].Path)) node.Children.RemoveAt(i);

        var existing = new HashSet<string>(node.Children.Select(c => c.Path), names);
        var inserted = new List<FilePaneTreeNode>();
        foreach (var folder in folders)
        {
            if (existing.Contains(folder.Path)) continue;
            var made = new FilePaneTreeNode(folder.ShownName, folder.Path, node.Source, node.Showing);
            InsertSorted(node.Children, made, names);
            inserted.Add(made);
        }
        // Same as a first read: a refreshed node's expanders are settled off the pane's thread.
        _ = FilePaneTreeNode.ProbeExpandersAsync(inserted);
    }

    private static void InsertSorted(ObservableCollection<FilePaneTreeNode> children, FilePaneTreeNode node, StringComparer names)
    {
        for (var i = 0; i < children.Count; i++)
        {
            if (names.Compare(node.Name, children[i].Name) < 0)
            {
                children.Insert(i, node);
                return;
            }
        }
        children.Add(node);
    }

    private async Task<bool> TryExpandToAsync(FilePaneTreeNode node, string target, int ticket)
    {
        if (ticket != _expandTicket) return true;   // overtaken: stop walking, and stop the caller too

        if (node.Kind != FilePaneNodeKind.Home && string.Equals(node.Path, target, NameComparison))
        {
            SelectedTreeNode = node;
            node.IsExpanded = true;
            return true;
        }

        // Only descend where the target lies — home holds every place, so it is always gone into.
        if (node.Kind != FilePaneNodeKind.Home && !_source.IsWithin(target, node.Path)) return false;

        node.IsExpanded = true; // starts the read, if nothing has yet
        await node.LoadChildrenAsync();

        foreach (var child in node.Children.ToList())
            if (await TryExpandToAsync(child, target, ticket)) return true;
        return false;
    }
}
