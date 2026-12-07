using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Tabular.Detection;
using Nexaflow.Features.Tabular.Models;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// One column of the grid: its header and the type it is read as (its glyph); whether it is picked out for filtering, which puts its
/// filter in the side panel and washes its cells; which way the rows are ordered by it; its filter and the editor that sets it; and what the
/// rows in view hold of it (<see cref="Sample"/>), which its actions are offered from.
/// </summary>
public sealed partial class TabularColumnViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private string _header = string.Empty;

    [ObservableProperty] private CsvDataType _detectedType = CsvDataType.String;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(Title), nameof(TypeName))]
    private CsvDataType _displayType = CsvDataType.String;

    /// <summary>True iff the person set the type (Evaluate as). Otherwise the type widens from the rows in view as they are read.</summary>
    [ObservableProperty] private bool _isTypeExplicit;

    /// <summary>0-based index in the current effective column layout.</summary>
    [ObservableProperty] private int _index;

    /// <summary>Whether the column is picked out for filtering: its filter shows in the side panel, and its cells are washed.</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>Which way the rows are ordered by this column; null while they are not.</summary>
    [ObservableProperty] private ListSortDirection? _sortDirection;

    /// <summary>The filter, its kind following <see cref="DisplayType"/>.</summary>
    [ObservableProperty] private ColumnFilter _filter = new StringColumnFilter();

    /// <summary>The editor the filter panel shows for <see cref="Filter"/>.</summary>
    [ObservableProperty] private ColumnFilterEditor _filterEditor;

    public TabularColumnViewModel() => _filterEditor = ColumnFilterEditor.For(this);

    /// <summary>What the rows in view hold of the column.</summary>
    public SampledColumn Sample { get; } = new();

    /// <summary>The type's glyph, drawn before the header.</summary>
    public string Glyph => CsvDataTypeIcons.Glyph(DisplayType);

    /// <summary>The type in the person's words.</summary>
    public string TypeName => TabularDisplayText.TypeName(DisplayType);

    /// <summary>The glyph and the header, as the filter panel heads the column's editor.</summary>
    public string Title => $"{Glyph}  {Header}";

    /// <summary>Forces a Filter-changed notification when only inner state of the existing filter object changed.</summary>
    public void NotifyFilterChanged() => OnPropertyChanged(nameof(Filter));

    // A type of another kind is filtered by a filter of its kind.
    partial void OnDisplayTypeChanged(CsvDataType value) => Filter = ColumnFilter.ForType(value);

    partial void OnFilterChanged(ColumnFilter value) => FilterEditor = ColumnFilterEditor.For(this);

    /// <summary>The header — what the column's header reads as to UI Automation.</summary>
    public override string ToString() => Header;
}
