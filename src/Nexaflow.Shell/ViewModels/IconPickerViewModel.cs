using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Icons;
using Nexaflow.Interaction.Grid;
using Nexaflow.Localization;

namespace Nexaflow.Shell.Controls;

/// <summary>One of the set chips above the grid. <see cref="Set"/> null is "All".</summary>
public sealed record IconFilterOption(string Label, IconSet? Set, string AutomationId);

/// <summary>An icon in the grid, and whether it is the one picked.</summary>
public sealed partial class IconCell(IconEntry entry, string automationId) : ObservableObject
{
    public IconEntry Entry { get; } = entry;

    public string AutomationId { get; } = automationId;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A row of the grid. The grid is rows so it can virtualise on a plain stack panel.</summary>
public sealed record IconRow(IReadOnlyList<IconCell> Cells);

/// <summary>
/// The searchable icon grid behind <see cref="IconPicker"/>: a query, a set to search in, and the matches cut into
/// rows as wide as the picker has room for.
/// </summary>
public sealed partial class IconPickerViewModel : ObservableObject
{
    private IReadOnlyList<IconCell> _cells = [];

    public IconPickerViewModel(string automationPrefix = "IconPicker")
    {
        _automationPrefix = automationPrefix;
        _filters          = BuildFilters(automationPrefix);
        _selectedFilter   = _filters[0];
        Refresh();
    }

    /// <summary>The set chips; rebuilt with the prefix, since each carries an id made from it.</summary>
    [ObservableProperty]
    private IReadOnlyList<IconFilterOption> _filters;

    private static IReadOnlyList<IconFilterOption> BuildFilters(string prefix) =>
    [
        new(Str.Get("Shell.IconPicker.All"),          null,                  $"{prefix}_SetAll"),
        new(Str.Get("Shell.IconPicker.Emoji"),        IconSet.Emoji,         $"{prefix}_SetEmoji"),
        new(Str.Get("Shell.IconPicker.Fluent"),       IconSet.FluentRegular, $"{prefix}_SetFluent"),
        new(Str.Get("Shell.IconPicker.FluentFilled"), IconSet.FluentFilled,  $"{prefix}_SetFluentFilled"),
    ];

    /// <summary>Raised when the user picks an icon, as distinct from <see cref="Selected"/> being set from outside.</summary>
    public event Action<IconRef>? Picked;

    [ObservableProperty]
    private string _automationPrefix;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private IconFilterOption _selectedFilter;

    [ObservableProperty]
    private int _columns = 8;

    [ObservableProperty]
    private IReadOnlyList<IconRow> _rows = [];

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private IconRef _selected;

    /// <summary>Every match, in order — what <see cref="Rows"/> is cut from.</summary>
    public IReadOnlyList<IconCell> Cells => _cells;

    partial void OnAutomationPrefixChanged(string value)
    {
        var set = SelectedFilter.Set;
        Filters = BuildFilters(value);
        _selectedFilter = Filters.First(f => f.Set == set);
        OnPropertyChanged(nameof(SelectedFilter));
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    partial void OnSelectedFilterChanged(IconFilterOption value) => Refresh();

    partial void OnColumnsChanged(int value) => Cut();

    partial void OnSelectedChanged(IconRef value)
    {
        foreach (var cell in _cells) cell.IsSelected = cell.Entry.Icon == value;
    }

    [RelayCommand]
    private void Pick(IconCell? cell)
    {
        if (cell is null) return;
        Selected = cell.Entry.Icon;
        Picked?.Invoke(cell.Entry.Icon);
    }

    /// <summary>
    /// Where a key moving through the grid goes from the cell at <paramref name="from"/>, by its place in <see cref="Cells"/>: the arrows a
    /// cell or a row along, Page Up and Page Down <paramref name="rowsInView"/> rows, Home and End to the row's ends, Ctrl+Home and
    /// Ctrl+End to the grid's. Up and Down stay put at the top and bottom rather than jump along the row.
    /// </summary>
    public int CellAlong(int from, GridMove move, int rowsInView)
    {
        if (_cells.Count == 0) return -1;
        from = Math.Clamp(from, 0, _cells.Count - 1);
        var width = Math.Max(1, Columns);
        var page  = width * Math.Max(1, rowsInView);
        var rowAt = from - from % width;

        var to = move switch
        {
            GridMove.Left     => from - 1,
            GridMove.Right    => from + 1,
            GridMove.Up       => from - width >= 0 ? from - width : from,
            GridMove.Down     => from + width < _cells.Count ? from + width : from,
            GridMove.PageUp   => from - page >= 0 ? from - page : from % width,
            GridMove.PageDown => from + page < _cells.Count ? from + page : _cells.Count - 1,
            GridMove.RowStart => rowAt,
            GridMove.RowEnd   => rowAt + width - 1,
            GridMove.First    => 0,
            GridMove.Last     => _cells.Count - 1,
            _                 => from,
        };
        return Math.Clamp(to, 0, _cells.Count - 1);
    }

    private void Refresh()
    {
        _cells = IconCatalog.Search(SearchText, SelectedFilter?.Set)
            .Select(e => new IconCell(e, CellId(e)) { IsSelected = e.Icon == Selected })
            .ToList();
        Summary = _cells.Count == 0
            ? Str.Get("Shell.IconPicker.NoMatches")
            : Str.Format("Shell.IconPicker.Count", _cells.Count);
        OnPropertyChanged(nameof(Cells));
        Cut();
    }

    private void Cut()
    {
        var width = Math.Max(1, Columns);
        var rows  = new List<IconRow>((_cells.Count + width - 1) / width);
        for (var i = 0; i < _cells.Count; i += width)
            rows.Add(new IconRow(_cells.Skip(i).Take(width).ToList()));
        Rows = rows;
    }

    /// <summary>An id a journey can name without typing an emoji: the set, then the name with its spaces taken out.</summary>
    private string CellId(IconEntry entry)
        => $"{AutomationPrefix}_Icon_{entry.Icon.Set}_{entry.Name.Replace(" ", string.Empty).Replace("-", string.Empty)}";
}
