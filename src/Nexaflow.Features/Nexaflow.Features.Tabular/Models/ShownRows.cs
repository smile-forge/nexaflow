namespace Nexaflow.Features.Tabular.Models;

/// <summary>
/// Which of the file's rows the grid shows, in order: every row, by its place in the file; or rows picked out — those a filter lets through,
/// added as a scan finds them, or the rows a search's hits name. A place in the grid is a position here, and the row it shows is
/// <see cref="RowAt"/>.
/// <para>
/// Every row costs nothing to hold, however long the file. A picked list is kept in file order, so a row's position is found by halving it
/// rather than by walking it.
/// </para>
/// </summary>
public sealed class ShownRows
{
    private List<int>? _picked;
    private int _everyRow;

    /// <summary>Whether every row of the file is shown.</summary>
    public bool IsEveryRow => _picked is null;

    /// <summary>Whether the list is all there will be: false while a scan is still finding rows to add.</summary>
    public bool IsComplete { get; private set; } = true;

    public int Count => _picked?.Count ?? _everyRow;

    /// <summary>The row of the file shown at <paramref name="position"/>.</summary>
    public int RowAt(int position) => _picked is null ? position : _picked[position];

    /// <summary>Where <paramref name="row"/> is shown, or -1 where it is not.</summary>
    public int PositionOf(int row)
    {
        if (_picked is null) return row >= 0 && row < _everyRow ? row : -1;
        var at = _picked.BinarySearch(row);
        return at >= 0 ? at : -1;
    }

    /// <summary>Shows every one of the file's <paramref name="count"/> rows.</summary>
    public void ShowEveryRow(int count)
    {
        _picked   = null;
        _everyRow = Math.Max(0, count);
        IsComplete = true;
    }

    /// <summary>The file was found to have <paramref name="count"/> rows; while every row is shown, so many are.</summary>
    public void Resize(int count)
    {
        if (_picked is null) _everyRow = Math.Max(0, count);
    }

    /// <summary>Shows <paramref name="rows"/> alone, in file order; <paramref name="complete"/> false while more are still to be found.</summary>
    public void ShowPicked(IEnumerable<int> rows, bool complete)
    {
        _picked = [.. rows.Distinct().Order()];
        IsComplete = complete;
    }

    /// <summary>Adds rows a scan found further on in the file — each beyond every row already picked.</summary>
    public void Append(IReadOnlyList<int> rows)
    {
        _picked ??= [];
        _picked.AddRange(rows);
    }

    /// <summary>The scan finished: nothing more will be added.</summary>
    public void Complete() => IsComplete = true;
}
