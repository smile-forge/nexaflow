namespace Nexaflow.Interaction.Grid;

/// <summary>
/// The arithmetic behind a rubber-band selection: a point down the list becomes a row index, and two indexes become the run of
/// rows the band covers.
/// <para>
/// It works in <em>index</em> space rather than pixel space, and that is the whole point. A virtualizing grid makes a row only
/// while it is on screen, so a band that reaches past the viewport — or auto-scrolls into rows never made — cannot be resolved
/// by hitting rows; the row extents say where every row is, made or not.
/// </para>
/// </summary>
public static class MarqueeRange
{
    /// <summary>
    /// The row at <paramref name="offset"/> from the top of the whole list. Below the last row it is
    /// <see cref="RowExtents.Count"/> — one past the end — and that is not an error but the ordinary case: a band is started in
    /// the empty space <em>under</em> the rows, the only place a press can land without being a click on a row.
    /// </summary>
    public static int IndexAt(RowExtents rows, double offset)
    {
        if (rows.Count == 0 || double.IsNaN(offset) || double.IsInfinity(offset)) return rows.Count;
        if (offset >= rows.Total) return rows.Count;
        return rows.IndexAt(offset);
    }

    /// <summary>
    /// The inclusive run of rows a band between two indexes covers, or null when it covers none — a band drawn entirely in the
    /// empty space below the last row, which is how dragging a box over nothing ends up clearing the selection rather than
    /// being a special case anywhere else.
    /// </summary>
    public static IndexRange? Resolve(int anchorIndex, int currentIndex, int itemCount)
    {
        if (itemCount <= 0) return null;

        var first = Math.Max(0, Math.Min(anchorIndex, currentIndex));
        var last = Math.Min(itemCount - 1, Math.Max(anchorIndex, currentIndex));

        return first > last ? null : new IndexRange(first, last);
    }
}
