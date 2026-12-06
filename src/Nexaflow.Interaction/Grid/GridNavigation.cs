namespace Nexaflow.Interaction.Grid;

/// <summary>A move the keyboard makes in a grid.</summary>
public enum GridMove
{
    Up,
    Down,
    Left,
    Right,
    PageUp,
    PageDown,

    /// <summary>Home: the first cell of the row, or the first row where a grid picks out whole rows.</summary>
    RowStart,

    /// <summary>End: the last cell of the row, or the last row where a grid picks out whole rows.</summary>
    RowEnd,

    /// <summary>Ctrl+Home: the first cell of the first row.</summary>
    First,

    /// <summary>Ctrl+End: the last cell of the last row.</summary>
    Last,

    /// <summary>Tab: the next cell along, then the first of the next row.</summary>
    Next,

    /// <summary>Shift+Tab: the cell before, then the last of the row above.</summary>
    Previous,
}

/// <summary>Where a keyboard move lands in a grid of <c>rows × columns</c>, from where the keyboard is now.</summary>
public static class GridNavigation
{
    /// <summary>
    /// The cell <paramref name="move"/> lands on from <paramref name="from"/>, held inside the grid; a grid where the keyboard is
    /// nowhere yet starts from its first cell. <paramref name="rowsPerPage"/> is how many rows a page key passes. Where a grid
    /// picks out whole rows (<paramref name="byRow"/>), Home and End go to the first and the last row, as a list's do. Nothing
    /// to land on gives <see cref="GridCell.None"/>.
    /// </summary>
    public static GridCell Target(GridCell from, GridMove move, int rows, int columns, int rowsPerPage, bool byRow)
    {
        if (rows <= 0) return GridCell.None;
        var lastRow = rows - 1;
        var lastColumn = Math.Max(0, columns - 1);

        if (from.Row < 0 || from.Column < 0)
        {
            var start = new GridCell(Math.Max(0, from.Row), Math.Max(0, from.Column));
            if (from.Row < 0) return start;   // the first press only puts the keyboard somewhere
            from = start;
        }

        int row = from.Row, column = Math.Min(from.Column, lastColumn);
        var page = Math.Max(1, rowsPerPage - 1);   // a page keeps the row it left in view, as a list's does

        switch (move)
        {
            case GridMove.Up: row--; break;
            case GridMove.Down: row++; break;
            case GridMove.Left: column--; break;
            case GridMove.Right: column++; break;
            case GridMove.PageUp: row -= page; break;
            case GridMove.PageDown: row += page; break;
            case GridMove.RowStart when byRow: row = 0; break;
            case GridMove.RowStart: column = 0; break;
            case GridMove.RowEnd when byRow: row = lastRow; break;
            case GridMove.RowEnd: column = lastColumn; break;
            case GridMove.First: row = 0; column = 0; break;
            case GridMove.Last: row = lastRow; column = lastColumn; break;
            case GridMove.Next when column < lastColumn: column++; break;
            case GridMove.Next when row < lastRow: row++; column = 0; break;
            case GridMove.Next: break;
            case GridMove.Previous when column > 0: column--; break;
            case GridMove.Previous when row > 0: row--; column = lastColumn; break;
            case GridMove.Previous: break;
        }

        return new GridCell(Math.Clamp(row, 0, lastRow), Math.Clamp(column, 0, lastColumn));
    }
}
