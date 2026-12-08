using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Features.WindowsApps.ViewModels;

/// <summary>
/// The rows the installed-apps grid shows: the scanned apps the name filter lets through, in the order of the column last
/// sorted by. It orders itself — the grid hands it a header click as <see cref="SortBy"/> — so a rescan, a filter or a
/// measured size lands in the order the reader chose. A filter or a re-sort after a measurement keeps the rows it already
/// shows and says only what moved, so the selection and the scroll position stay where the reader left them.
/// </summary>
public sealed class InstalledAppRows : RangeObservableCollection<InstalledAppItem>, ISortableRows
{
    private IReadOnlyList<InstalledAppItem> _all = [];
    private AppNameFilter _filter = AppNameFilter.None;

    /// <summary>The column the rows are ordered by — one of <see cref="InstalledAppOrder"/>'s keys.</summary>
    public string SortKey { get; private set; } = InstalledAppOrder.Name;

    public bool SortAscending { get; private set; } = true;

    /// <summary>Takes a fresh scan: a new list, read from its start.</summary>
    public void Hold(IReadOnlyList<InstalledAppItem> all)
    {
        _all = all;
        ReplaceAll(Shown());
    }

    /// <summary>Shows only the apps <paramref name="filter"/> lets through.</summary>
    public void ShowOnly(AppNameFilter filter)
    {
        _filter = filter;
        Settle();
    }

    public void SortBy(string key, bool ascending)
    {
        SortKey       = key;
        SortAscending = ascending;
        ReplaceAll(Shown());
    }

    /// <summary>The scan's own order — by name — which is where a header clicked a third time returns.</summary>
    public void RestoreOwnOrder() => SortBy(InstalledAppOrder.Name, ascending: true);

    /// <summary>Re-orders after the value under <paramref name="key"/> changed for some apps, if the rows are ordered by it.</summary>
    public void Reorder(string key)
    {
        if (string.Equals(key, SortKey, StringComparison.Ordinal)) Settle();
    }

    private void Settle() => MatchTo<InstalledAppItem>(Shown(), row => row, ReferenceEqualityComparer.Instance, (_, _) => true);

    private List<InstalledAppItem> Shown() =>
        _all.Where(row => _filter.Matches(row.Name))
            .OrderBy(row => row.App, InstalledAppOrder.By(SortKey, SortAscending))
            .ToList();
}
