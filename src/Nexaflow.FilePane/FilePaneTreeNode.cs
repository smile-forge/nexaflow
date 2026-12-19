using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Tree;

namespace Nexaflow.FilePane;

/// <summary>What a node of the folder tree stands for.</summary>
public enum FilePaneNodeKind { Folder, Place, Home }

/// <summary>
/// A node of a pane's folder tree: home, one of the places it lists, or a folder. Its subfolders are read the first time it
/// is opened, through the pane's source; until then an expander shows only once the source has said it holds folders.
/// </summary>
public sealed class FilePaneTreeNode : ITreeNode, IClipboardText
{
    private bool _isExpanded;
    private string _name;

    /// <summary>The source the node reads its children through; null only for <see cref="Dummy"/>, which reads nothing.</summary>
    private readonly IFilePaneSource? _source;

    /// <summary>A folder node, reading its children through <paramref name="source"/> and showing those <paramref name="showing"/>
    /// lets through — every one, without it.</summary>
    public FilePaneTreeNode(string name, string path, IFilePaneSource source, FilePaneShowing? showing = null)
        : this(name, path, FilePaneNodeKind.Folder, null, source, showing) { }

    /// <summary>Home's node: its children are the places it lists, put there by the navigation.</summary>
    public static FilePaneTreeNode ForHome(FilePaneHome home, IFilePaneSource source, FilePaneShowing? showing = null)
        => new(home.Label, home.Path, FilePaneNodeKind.Home, null, source, showing);

    /// <summary>A place's node, sharing the row home lists for it, so what its owner finds out shows in both.</summary>
    public static FilePaneTreeNode ForPlace(FilePaneItem place, IFilePaneSource source, FilePaneShowing? showing = null)
        => new(place.ShownName, place.Path, FilePaneNodeKind.Place, place, source, showing);

    private FilePaneTreeNode(string name, string path, FilePaneNodeKind kind, FilePaneItem? place, IFilePaneSource? source, FilePaneShowing? showing)
    {
        _name   = name;
        Path    = path;
        Kind    = kind;
        _source = source;
        Showing = showing ?? new FilePaneShowing();
        Children.CollectionChanged += OnChildrenChanged;
        if (place is not null) Rebind(place);

        // Deliberately no reading here. Whether a node gets an expander costs a read of the folder, and a parent builds one
        // child per subfolder — so the probe is done for the whole batch off the pane's thread (ProbeExpandersAsync).
    }

    /// <summary>The placeholder row under a node not yet read.</summary>
    private FilePaneTreeNode(string name)
    {
        _name   = name;
        Path    = string.Empty;
        Kind    = FilePaneNodeKind.Folder;
        Showing = new FilePaneShowing();
    }

    /// <summary>Which of the folders under it the node shows — its pane's, shared by every node of the tree.</summary>
    internal FilePaneShowing Showing { get; }

    /// <summary>The placeholder that keeps an expander showing before the node's children are read.</summary>
    internal static readonly FilePaneTreeNode Dummy = new("…");

    public string Path { get; }

    public FilePaneNodeKind Kind { get; }

    /// <summary>The row home lists for this place; null for home and for a folder.</summary>
    public FilePaneItem? Item { get; private set; }

    /// <summary>What the place's owner has found out about it — its picture, whether it is there; null for home and for a folder.</summary>
    public PlaceFacts? Place => Item?.Place;

    /// <summary>
    /// Follows <paramref name="place"/> — the row home lists for this place now, which a fresh reading of home replaces — so the
    /// node keeps its expanded state while it is settled as its owner hears back from the place: its name, its picture, and,
    /// once it is there and holds folders, an expander.
    /// </summary>
    internal void Rebind(FilePaneItem place)
    {
        if (ReferenceEquals(place, Item)) return;
        if (Item is { } previous)
        {
            previous.PropertyChanged -= OnPlaceRowChanged;
            if (previous.Place is { } previousFacts) previousFacts.PropertyChanged -= OnPlaceFactsChanged;
        }

        Item = place;
        place.PropertyChanged += OnPlaceRowChanged;
        if (place.Place is { } facts)
        {
            facts.PropertyChanged += OnPlaceFactsChanged;
            OfferExpander(facts);
        }
        Name = place.ShownName;
        OnPropertyChanged(nameof(Item));
        OnPropertyChanged(nameof(Place));
    }

    private void OnPlaceRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FilePaneItem.ShownName) or nameof(FilePaneItem.Name) && Item is { } place) Name = place.ShownName;
    }

    private void OnPlaceFactsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaceFacts.Status) or nameof(PlaceFacts.HasChildren) && Item?.Place is { } facts) OfferExpander(facts);
    }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    public RangeObservableCollection<FilePaneTreeNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    /// <summary>The placeholder is no folder of its own: it stands in for a node's folders until they are read.</summary>
    bool ITreeNode.IsPlaceholder => ReferenceEquals(this, Dummy);

    /// <summary>Whether the node has folders under it — or, not yet read, is known to: what its expander is drawn for.</summary>
    public bool HasChildren => Children.Count > 0;

    /// <summary>What <see cref="HasChildren"/> was last told as, so it is told only when it turns.</summary>
    private bool _toldHasChildren;

    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (HasChildren == _toldHasChildren) return;
        _toldHasChildren = HasChildren;
        OnPropertyChanged(nameof(HasChildren));
    }

    /// <summary>A place is opened only once it is there: a drive still answering, or gone, does not expand.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            if (Item?.Place is { CanGoInto: false }) return;
            _isExpanded = value;
            OnPropertyChanged();
            if (value) _ = LoadChildrenAsync();
        }
    }

    public string ClipboardText => Path;

    /// <summary>The source the node reads through.</summary>
    internal IFilePaneSource Source => _source ?? throw new InvalidOperationException("The placeholder row reads nothing.");

    /// <summary>The read of this node's children, once started; every expand after the first awaits the same one.</summary>
    private Task? _childrenLoad;

    /// <summary>Whether this node's children have been asked for. Explicit rather than inferred from the placeholder: the
    /// expander is settled asynchronously, so "no children" is ambiguous between "not probed yet" and "genuinely empty".</summary>
    internal bool ChildrenLoaded => _childrenLoad is not null;

    /// <summary>
    /// Reads this node's children — once; a second expand awaits the first read. Expand-to-path awaits it before it walks
    /// <see cref="Children"/>, so the walk never sees a list still being read.
    /// </summary>
    internal Task LoadChildrenAsync() => _childrenLoad ??= ReadChildrenAsync();

    private async Task ReadChildrenAsync()
    {
        // Home's children are its places, put there by the navigation from the rows home lists.
        if (_source is null || Kind == FilePaneNodeKind.Home) return;

        var folders = await _source.ChildFoldersAsync(Path, CancellationToken.None);
        var made    = new List<FilePaneTreeNode>(folders.Count);
        foreach (var folder in folders)
            if (Showing.Shows(folder)) made.Add(new FilePaneTreeNode(folder.ShownName, folder.Path, _source, Showing));

        // One notification for the lot: an Add per child is one per folder, and a folder can hold tens of thousands.
        Children.ReplaceAll(made);
        _ = ProbeExpandersAsync(made);
    }

    /// <summary>A place gets its expander once it is there and holds folders — not before, so the tree never offers to open
    /// something that is not there.</summary>
    private void OfferExpander(PlaceFacts facts)
    {
        if (facts.CanGoInto && facts.HasChildren && Children.Count == 0 && !ChildrenLoaded)
            Children.Add(Dummy);
    }

    /// <summary>How many folders the expander probe reads at once: enough to hide a remote place's round trips, few enough not
    /// to queue the thread pool behind a wide folder.</summary>
    private const int ProbeParallelism = 8;

    /// <summary>
    /// Settles the expander on a freshly built batch of sibling nodes, off the pane's thread: the children appear at once and
    /// each expander arrives when its answer does, <see cref="ProbeParallelism"/> folders at a time. Awaited from the pane's
    /// thread, so the continuation returns there and the collection is changed on the thread that owns it.
    /// </summary>
    internal static async Task ProbeExpandersAsync(IReadOnlyList<FilePaneTreeNode> nodes)
    {
        if (nodes.Count == 0) return;

        var expandable = new bool[nodes.Count];
        await Task.Run(() => Parallel.ForAsync(0, nodes.Count, new ParallelOptions { MaxDegreeOfParallelism = ProbeParallelism },
            async (i, ct) =>
            {
                try { expandable[i] = await nodes[i].Source.HasChildFoldersAsync(nodes[i].Path, ct); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { expandable[i] = false; }
            }));

        for (var i = 0; i < nodes.Count; i++)
        {
            // ChildrenLoaded is the load-bearing half of this test: a node can be expanded while its probe is still out —
            // expand-to-path does exactly that — and a placeholder dropped in afterwards would stay under a node already read.
            if (expandable[i] && !nodes[i].ChildrenLoaded && nodes[i].Children.Count == 0)
                nodes[i].Children.Add(Dummy);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
