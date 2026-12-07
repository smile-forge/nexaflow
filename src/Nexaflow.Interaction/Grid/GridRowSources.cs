namespace Nexaflow.Interaction.Grid;

/// <summary>
/// A list of rows that orders itself. A grid over one hands it a header's sort rather than ordering what it holds — the only
/// right answer for rows the grid never holds all of: a window onto a file a million rows long, a model's own tree. The list
/// then says what changed as any list does (a Reset, or the moves it made), and the grid shows it.
/// </summary>
public interface ISortableRows
{
    /// <summary>Orders the rows by the value at <paramref name="key"/> — a column's sort key — one way or the other.</summary>
    void SortBy(string key, bool ascending);

    /// <summary>
    /// Puts the rows back in the list's own order — the order it had before any sort — as a header clicked a third time asks, where
    /// its grid lets a header return there.
    /// </summary>
    void RestoreOwnOrder();
}

/// <summary>
/// A list of rows that filters itself. A grid over one hands it its row filter rather than hiding rows itself, for the same
/// reason a <see cref="ISortableRows"/> sorts itself: only the list can see every row it stands for.
/// </summary>
public interface IFilterableRows
{
    /// <summary>Shows only the rows <paramref name="shows"/> lets through; all of them when it is null.</summary>
    void FilterBy(Func<object?, bool>? shows);
}

/// <summary>
/// A list of rows that holds only a window of those it stands for — a file a billion rows long, a stream still arriving. Its
/// <c>Count</c> is every row, and a row it has not read is <c>null</c> until it has. A grid over one never walks it, for a walk
/// would read the whole file: it finds an item's row through the list's own <see cref="System.Collections.IList.IndexOf"/>,
/// which answers without a walk; it reads the rows a copy needs through <see cref="ReadRowsAsync"/>; it finds a row by its
/// name only where the list is <see cref="IFindableRows"/> too; and it sorts or filters the rows only where the list does so
/// itself (<see cref="ISortableRows"/>, <see cref="IFilterableRows"/>), never by itself.
/// </summary>
public interface IWindowedRows
{
    /// <summary>
    /// The items of the <paramref name="count"/> rows from <paramref name="first"/>, in order, read from wherever the list reads
    /// them — none left <c>null</c> for not having been read yet. Asked a run at a time, as a copy goes down a selection.
    /// </summary>
    ValueTask<IReadOnlyList<object?>> ReadRowsAsync(int first, int count, CancellationToken ct);
}

/// <summary>
/// A list of rows that finds a row by how its name begins, as letters typed into a grid ask, itself — for the same reason a
/// <see cref="ISortableRows"/> sorts itself: only the list can see every row it stands for.
/// </summary>
public interface IFindableRows
{
    /// <summary>
    /// The first row from <paramref name="from"/> on, going round past the last, whose value at <paramref name="key"/> — the
    /// naming column's sort key — begins with <paramref name="prefix"/>, ignoring case as the user's language does; -1 where
    /// none does.
    /// </summary>
    Task<int> FindRowAsync(string key, string prefix, int from, CancellationToken ct);
}
