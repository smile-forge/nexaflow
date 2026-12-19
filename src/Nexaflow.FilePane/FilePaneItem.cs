using System.ComponentModel;
using System.Runtime.CompilerServices;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.FilePane;

/// <summary>
/// A row a pane lists: a file or folder of the place open, or — where the pane is home — one of the places it can go, with its
/// <see cref="Place"/>. Built by the place's owner as it lists; what a later reading of the same path says is taken on in place
/// (<see cref="TakeOn"/>), so a row the person is looking at stays where it is.
/// </summary>
public class FilePaneItem : INotifyPropertyChanged, IClipboardText
{
    private string _name = string.Empty;
    private string? _shownName;
    private long _size;
    private DateTime _modified;
    private UnixFileMode? _posixMode;
    private string? _owner;
    private string? _group;
    private FilePaneMark? _mark;
    private IReadOnlyDictionary<string, object?> _facets = NoFacets;
    private long _statusRevision;
    private string? _typeName;

    /// <summary>The facets of a row whose owner adds no columns.</summary>
    public static IReadOnlyDictionary<string, object?> NoFacets { get; } = new Dictionary<string, object?>();

    /// <summary>The name its path holds — on a location, the segment (<c>at 12%3A30.txt</c>).</summary>
    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); OnPropertyChanged(nameof(ShownName)); }
    }

    /// <summary>The name as the row shows it: its place's own name for it — a Linux name in a WSL distro — where
    /// <see cref="Name"/> is the segment its path holds. The same as <see cref="Name"/> on this disk.</summary>
    public string ShownName
    {
        get => _shownName ?? _name;
        set { _shownName = value; OnPropertyChanged(); }
    }

    /// <summary>Where it is, as the pane holds paths.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>A folder, or something the pane browses into as one — an archive inside an archive.</summary>
    public bool IsFolder { get; init; }

    /// <summary>Its place hides it — Windows' hidden or system flag, or what a location counts as hidden — so a pane lists it
    /// only when it is asked to (<see cref="FilePaneShowing"/>).</summary>
    public bool IsHidden { get; init; }

    /// <summary>When the row was made where it is — copied, downloaded or saved here — where the place says; a file brought in keeps its old Modified.</summary>
    public DateTime? Created { get; init; }

    /// <summary>Whether the row is a <see cref="FilePaneStack"/>: files gathered into one row an arranged list shows in their place.</summary>
    public virtual bool IsStack => false;

    /// <summary>Whether the row is one of a stack's files, shown a step in beneath it while the stack is open.</summary>
    public bool InStack
    {
        get => _inStack;
        internal set
        {
            if (_inStack == value) return;
            _inStack = value;
            OnPropertyChanged();
        }
    }

    private bool _inStack;

    /// <summary>Inside an archive or another container: its icon is read from its name alone, nothing being on disk.</summary>
    public bool InContainer { get; init; }

    /// <summary>How far beneath the place listed an outline shows the row: 0 for what the place holds, one more for each folder
    /// opened in place on the way to it.</summary>
    public int Depth { get; internal set; }

    /// <summary>True while an outline shows what this folder holds beneath it.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        internal set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
        }
    }

    private bool _isExpanded;

    /// <summary>True while the host points the row out — a search's hit among the folders on the way to it — which a view washes.</summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            if (_isHighlighted == value) return;
            _isHighlighted = value;
            OnPropertyChanged();
        }
    }

    /// <summary>How surely the row stands in its place — set by its host — which a view shows by fading the row, or striking it
    /// through.</summary>
    public FilePaneStanding Standing
    {
        get => _standing;
        set
        {
            if (_standing == value) return;
            _standing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsTentative));
            OnPropertyChanged(nameof(IsWithdrawn));
        }
    }

    private FilePaneStanding _standing;

    public bool IsTentative => _standing == FilePaneStanding.Tentative;

    public bool IsWithdrawn => _standing == FilePaneStanding.Withdrawn;

    private bool _isHighlighted;

    /// <summary>One of the places home lists — a drive, a distro, a phone — with what its owner found out about it; null for a
    /// file or folder.</summary>
    public PlaceFacts? Place
    {
        get => _place;
        init
        {
            _place = value;
            if (value is not null) value.PropertyChanged += OnPlaceChanged;
        }
    }

    private readonly PlaceFacts? _place;

    /// <summary>A place's facts arrived: the columns drawn from them say so.</summary>
    private void OnPlaceChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlaceFacts.UsedBytes):
            case nameof(PlaceFacts.TotalBytes):
                OnPropertyChanged(nameof(SizeLabel));
                break;
            case nameof(PlaceFacts.KindLabel):
                OnPropertyChanged(nameof(TypeLabel));
                break;
        }
    }

    public long Size { get => _size; init => _size = value; }

    public DateTime Modified { get => _modified; init => _modified = value; }

    /// <summary>What the place calls this kind of thing ("Text Document", "File folder"), as Explorer's Type column says it;
    /// its owner names it as it lists.</summary>
    public string TypeName { get => _typeName ?? string.Empty; init => _typeName = value; }

    /// <summary>The POSIX permission bits its place reports, or null where it has none.</summary>
    public UnixFileMode? PosixMode { get => _posixMode; init => _posixMode = value; }

    /// <summary>The owner its place reports, or null where it has none.</summary>
    public string? Owner { get => _owner; init => _owner = value; }

    /// <summary>The group its place reports, or null where it has none.</summary>
    public string? Group { get => _group; init => _group = value; }

    /// <summary>Where a symbolic link points, or null when the row is not one.</summary>
    public string? LinkTarget { get; init; }

    /// <summary>A mark its owner puts beside the name — the badge of a companion file beside its photo — or null.</summary>
    public FilePaneMark? Mark
    {
        get => _mark;
        set { _mark = value; OnPropertyChanged(); }
    }

    /// <summary>What its owner's columns (<see cref="FilePaneFolder.Fields"/>) show for it, by each column's key.</summary>
    public IReadOnlyDictionary<string, object?> Facets
    {
        get => _facets;
        set
        {
            _facets = value;
            OnPropertyChanged();
        }
    }

    /// <summary>The row is a symbolic link; its icon carries a link arrow.</summary>
    public bool IsLink => LinkTarget is not null;

    /// <summary>Where the link points, after the name as <c>ls -l</c> shows it (<c>→ /usr/bin/python3.12</c>); empty for any
    /// other row.</summary>
    public string LinkTargetLabel => LinkTarget is { } target ? $"→ {target}" : string.Empty;

    /// <summary>The permissions as <c>ls -l</c> writes them — <c>drwxr-xr-x</c> — or empty where the place reports none.</summary>
    public string PermissionsLabel => _posixMode is { } mode ? FormatPermissions(mode, IsLink ? 'l' : IsFolder ? 'd' : '-') : string.Empty;

    public string TypeLabel => Place?.KindLabel ?? TypeName;

    public string SizeLabel
    {
        get
        {
            if (Place is { } place)
            {
                if (place.TotalBytes <= 0) return string.Empty;
                double used = (double)place.UsedBytes / place.TotalBytes * 100.0;
                return Str.Format("FilePane.Place.UsedFormat", SizeFormatter.FormatBytes(place.UsedBytes), used);
            }
            return IsFolder ? string.Empty : SizeFormatter.FormatBytes(_size);
        }
    }

    public string ModifiedLabel => Place is not null || _modified == DateTime.MinValue ? string.Empty : _modified.ToString("yyyy-MM-dd HH:mm");

    /// <summary>Moved on when the place said the row changed in a way its listing may not show — a cloud file downloaded — so
    /// a column drawn from outside the listing asks again.</summary>
    public long StatusRevision => _statusRevision;

    /// <summary>Has what is drawn from outside the listing asked again, the next time the row is drawn.</summary>
    public void RecheckStatus()
    {
        _statusRevision++;
        OnPropertyChanged(nameof(StatusRevision));
    }

    public string ClipboardText => Path;

    /// <summary>What a sort by <paramref name="key"/> orders the row by: a built-in column, or one of its owner's facets.</summary>
    public object? SortValueOf(string key) => key switch
    {
        FilePaneSortKeys.Name     => ShownName,
        FilePaneSortKeys.Modified => _modified,
        FilePaneSortKeys.Size     => Place is { } place ? place.TotalBytes : _size,
        FilePaneSortKeys.Type     => TypeLabel,
        _                     => _facets.TryGetValue(key, out var value) ? value : null,
    };

    /// <summary>
    /// Takes on what <paramref name="fresh"/> — a new reading of the same path — says, telling the view about each thing that
    /// changed. False where it is no longer the same kind of thing — a folder where there was a file, a place where there was
    /// none — and cannot stand for it.
    /// </summary>
    public bool TakeOn(FilePaneItem fresh)
    {
        if (fresh.IsFolder != IsFolder || (fresh.Place is null) != (Place is null)) return false;

        if (fresh._name != _name)
        {
            _name     = fresh._name;
            _typeName = fresh._typeName;
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(TypeName));
            OnPropertyChanged(nameof(TypeLabel));
            OnPropertyChanged(nameof(ShownName));
        }
        if (fresh._shownName != _shownName) ShownName = fresh.ShownName;
        if (fresh._size != _size)
        {
            _size = fresh._size;
            OnPropertyChanged(nameof(Size));
            OnPropertyChanged(nameof(SizeLabel));
        }
        if (fresh._modified != _modified)
        {
            _modified = fresh._modified;
            OnPropertyChanged(nameof(Modified));
            OnPropertyChanged(nameof(ModifiedLabel));
        }
        if (fresh._mark != _mark) Mark = fresh._mark;
        if (!SameFacets(fresh._facets, _facets))
        {
            _facets = fresh._facets;
            OnPropertyChanged(nameof(Facets));
        }
        if (fresh._posixMode != _posixMode)
        {
            _posixMode = fresh._posixMode;
            OnPropertyChanged(nameof(PosixMode));
            OnPropertyChanged(nameof(PermissionsLabel));
        }
        if (fresh._owner != _owner)
        {
            _owner = fresh._owner;
            OnPropertyChanged(nameof(Owner));
        }
        if (fresh._group != _group)
        {
            _group = fresh._group;
            OnPropertyChanged(nameof(Group));
        }
        if (Place is { } place && fresh.Place is { } freshPlace) place.TakeOn(freshPlace);

        return true;
    }

    private static bool SameFacets(IReadOnlyDictionary<string, object?> a, IReadOnlyDictionary<string, object?> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        foreach (var (key, value) in a)
            if (!b.TryGetValue(key, out var other) || !Equals(value, other)) return false;
        return true;
    }

    private static string FormatPermissions(UnixFileMode mode, char kind)
    {
        Span<char> text = stackalloc char[10];
        text[0] = kind;
        Triad(text[1..4], mode.HasFlag(UnixFileMode.UserRead), mode.HasFlag(UnixFileMode.UserWrite), mode.HasFlag(UnixFileMode.UserExecute),
              mode.HasFlag(UnixFileMode.SetUser), 's');
        Triad(text[4..7], mode.HasFlag(UnixFileMode.GroupRead), mode.HasFlag(UnixFileMode.GroupWrite), mode.HasFlag(UnixFileMode.GroupExecute),
              mode.HasFlag(UnixFileMode.SetGroup), 's');
        Triad(text[7..10], mode.HasFlag(UnixFileMode.OtherRead), mode.HasFlag(UnixFileMode.OtherWrite), mode.HasFlag(UnixFileMode.OtherExecute),
              mode.HasFlag(UnixFileMode.StickyBit), 't');
        return new string(text);

        // The third place shows a set-id or sticky bit in place of x: lower case with x, upper case without.
        static void Triad(Span<char> at, bool read, bool write, bool execute, bool special, char mark)
        {
            at[0] = read ? 'r' : '-';
            at[1] = write ? 'w' : '-';
            at[2] = special ? (execute ? mark : char.ToUpperInvariant(mark)) : execute ? 'x' : '-';
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>The sort keys of the columns every pane has; an owner's own columns sort by their <see cref="FilePaneField.Key"/>.</summary>
public static class FilePaneSortKeys
{
    public const string Name     = "Name";
    public const string Modified = "Modified";
    public const string Size     = "Size";
    public const string Type     = "Type";

    /// <summary>The place's own order, as it lists its rows — a row set in its host's order.</summary>
    public const string AsListed = "";
}

/// <summary>A mark its owner puts beside a row's name — a companion's badge, a search's verdict on a hit — with what it says when
/// pointed at, and how loudly it is drawn.</summary>
public sealed record FilePaneMark(string Glyph, string? Tip, FilePaneTone Tone = FilePaneTone.Accent)
{
    public bool IsMuted => Tone == FilePaneTone.Muted;

    public bool IsWarning => Tone == FilePaneTone.Warning;

    public bool IsDanger => Tone == FilePaneTone.Danger;
}

/// <summary>How loudly a mark is drawn.</summary>
public enum FilePaneTone
{
    /// <summary>In the accent colour: something the owner points out.</summary>
    Accent,

    /// <summary>Quietly: a state still to settle, which should not shout from a list mid-way.</summary>
    Muted,

    /// <summary>In the warning colour: worth a look.</summary>
    Warning,

    /// <summary>In the danger colour: what failed, or is on its way out.</summary>
    Danger,
}

/// <summary>How surely a row stands in its place.</summary>
public enum FilePaneStanding
{
    /// <summary>The row is what it says.</summary>
    Settled,

    /// <summary>Not yet looked at — a search's hit not yet checked — and drawn a little faded.</summary>
    Tentative,

    /// <summary>Found not to belong — checked, and no match — and struck through on its way out.</summary>
    Withdrawn,
}
