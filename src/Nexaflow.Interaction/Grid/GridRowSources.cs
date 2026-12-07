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
