namespace Nexaflow.FilePane;

/// <summary>Where a pane with nowhere else to be stands, and what it is called: This PC.</summary>
/// <param name="Label">Its name, as the crumb and the tree show it.</param>
/// <param name="Path">The path that stands for it; the pane opens it like any folder.</param>
public sealed record FilePaneHome(string Label, string Path);

/// <summary>One step of the way down to a place, as the breadcrumb shows it.</summary>
public sealed record FilePaneCrumb(string Label, string Path);

/// <summary>
/// A place the pane has opened, as its owner described it on opening: what it is called, how names are told apart there, what
/// can be done in it, and which columns its rows fill.
/// </summary>
public sealed record FilePaneFolder
{
    /// <summary>The place's path, as the pane holds it.</summary>
    public required string Path { get; init; }

    /// <summary>The place is <see cref="IFilePaneSource.Home"/>, listing the places the pane can go: drives, distros, phones.</summary>
    public bool IsHome { get; init; }

    /// <summary>An archive or a place inside one: virtual, so nothing is made in it and nothing watches it.</summary>
    public bool InContainer { get; init; }

    /// <summary>Whether a new file or folder can be made here.</summary>
    public bool CanCreate { get; init; }

    /// <summary>How two names are told apart here — case matters in a Linux distro, not on this disk.</summary>
    public StringComparison NameComparison { get; init; } = StringComparison.OrdinalIgnoreCase;

    /// <summary>The place reports POSIX permissions, owner and group, so its rows show them.</summary>
    public bool ShowsPosix { get; init; }

    /// <summary>The columns its owner adds to the rows here — where a file stands with its cloud provider, say.</summary>
    public IReadOnlyList<FilePaneField> Fields { get; init; } = [];
}

/// <summary>A column an owner adds to the pane for the places it shows: its key — the facet each row holds for it and the template a
/// view draws it with — its header, its width, whether it sorts, and where it stands among the pane's own columns.</summary>
public sealed record FilePaneField(string Key, string Header, double Width, bool Sortable = false,
                                   FilePaneFieldPlace Place = FilePaneFieldPlace.Leading);

/// <summary>Where an owner's column stands among the pane's own.</summary>
public enum FilePaneFieldPlace
{
    /// <summary>Before the name: a mark about the row — where a cloud file stands.</summary>
    Leading,

    /// <summary>Straight after the name: where the row is, for rows gathered from many folders — a search's hits.</summary>
    AfterName,

    /// <summary>After the pane's own columns: more about the file — what an archive entry is packed down to.</summary>
    Trailing,
}

/// <summary>A facet that is a quantity: sorted by its value and shown as its words — an archive entry's packed size, or the room
/// packing it saved.</summary>
public sealed record FilePaneMeasure(double Value, string Text) : IComparable
{
    public int CompareTo(object? other) => other is FilePaneMeasure measure ? Value.CompareTo(measure.Value) : 1;

    public override string ToString() => Text;
}

/// <summary>Why a place is being listed — which lets its owner reuse what it already knows, or ask again.</summary>
public enum FilePaneRead
{
    /// <summary>The pane arrived there.</summary>
    Browse,

    /// <summary>The person asked for it to be read again: nothing known may be reused.</summary>
    Refresh,

    /// <summary>It changed under the pane, which reads it again in place.</summary>
    Changed,
}

/// <summary>What changed in a watched place: the paths named, or all of it.</summary>
/// <param name="Paths">The rows' paths the change named; empty when it named none.</param>
/// <param name="Whole">Anything may have changed: the place is read again.</param>
public sealed record FilePaneChange(IReadOnlySet<string> Paths, bool Whole)
{
    /// <summary>Everything may have changed.</summary>
    public static FilePaneChange All { get; } = new(new HashSet<string>(), Whole: true);

    /// <summary>Whether the change may have touched <paramref name="path"/>.</summary>
    public bool Touches(string path) => Whole || Paths.Contains(path);
}

/// <summary>What opening a row came to.</summary>
public abstract record FilePaneOpening
{
    private FilePaneOpening() { }

    /// <summary>The row is to be browsed into — an archive expanding in place.</summary>
    public sealed record Browse(string Path) : FilePaneOpening;

    /// <summary>Its owner opened it; <paramref name="ChangedPlace"/> when doing so changed the place it is in.</summary>
    public sealed record Opened(bool ChangedPlace) : FilePaneOpening;

    /// <summary>It could not be opened, saying why.</summary>
    public sealed record Failed(string Message) : FilePaneOpening;
}

/// <summary>Which rows the person asked the list to show.</summary>
public enum FilePaneFilter { None, FoldersOnly, FilesOnly }

/// <summary>Which rows a listing puts first, before its sort key orders each group.</summary>
public enum FilePaneGrouping
{
    /// <summary>Folders, then files — the way a file browser lists a folder.</summary>
    FoldersFirst,

    /// <summary>Files, then folders — for a panel whose files are what is wanted from it, dragged out onto something else.</summary>
    FilesFirst,

    /// <summary>As the place lists them, folders among files — a row set in its host's order.</summary>
    AsListed,
}
