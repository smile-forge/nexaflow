using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// One row of the table as the grid shows it: where it is in the file, its cells — one for every column, so a short row reads as blanks
/// rather than as missing cells — and whether a "?" search found it.
/// </summary>
public sealed partial class TabularRowViewModel : ObservableObject
{
    public TabularRowViewModel(int absoluteIndex, IReadOnlyList<string> cells)
    {
        AbsoluteIndex = absoluteIndex;
        Cells         = cells;
    }

    /// <summary>0-based index of the row in the file (or in a small file's current order), not counting any header.</summary>
    public int AbsoluteIndex { get; }

    public IReadOnlyList<string> Cells { get; }

    /// <summary>The row's number as the "#" column shows it: its place in the file, counted from one.</summary>
    public string Number => (AbsoluteIndex + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>Whether the row's number is odd-placed — the grid shades every other row.</summary>
    public bool IsAlternate => (AbsoluteIndex & 1) == 1;

    /// <summary>True when a "?" search matched a cell in this row.</summary>
    [ObservableProperty] private bool _isSearchHit;
}
