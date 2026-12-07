using System.Globalization;
using Nexaflow.IO.Hdf5;

namespace Nexaflow.Features.Hdf5.Models;

/// <summary>
/// A frozen slice: how an N-D dataset lies on a 2-D table at one moment, safe to read off the UI thread. It turns a run of table rows
/// into the selection that reads them, and a read block back into the rows' cells. <see cref="RowAxis"/> is -1 for a scalar,
/// <see cref="ColumnAxis"/> -1 when there is one value column (1-D data) or the columns are compound members.
/// </summary>
public sealed record Hdf5SliceView(
    Hdf5Dataspace Space, Hdf5Type Type, int RowAxis, int ColumnAxis,
    ulong ColumnOffset, ulong ColumnCount, IReadOnlyList<ulong> Fixed)
{
    public ulong RowExtent => Space.Kind switch
    {
        Hdf5SpaceKind.Scalar => 1,
        Hdf5SpaceKind.Null   => 0,
        _                    => RowAxis >= 0 ? Space.Shape[RowAxis] : 0,
    };

    /// <summary>Whether each cell is a value of its own, laid out one per element across the columns' dimension.</summary>
    public bool HasElementColumns => Type.Class != Hdf5TypeClass.Compound && ColumnAxis >= 0;

    public IReadOnlyList<string> ColumnNames(string datasetName) =>
        Type.Class == Hdf5TypeClass.Compound
            ? [.. Type.Fields.Select(f => f.Name)]
            : ColumnAxis >= 0
                ? [.. Enumerable.Range(0, (int)ColumnCount).Select(c => (ColumnOffset + (ulong)c).ToString(CultureInfo.InvariantCulture))]
                : [datasetName];

    public Hdf5Selection SelectionFor(ulong rowStart, ulong rowCount)
    {
        if (Space.Kind != Hdf5SpaceKind.Simple) return Hdf5Selection.Scalar;
        var start = new ulong[Space.Rank];
        var count = new ulong[Space.Rank];
        for (int d = 0; d < Space.Rank; d++)
        {
            if (d == RowAxis)         { start[d] = rowStart;     count[d] = rowCount; }
            else if (d == ColumnAxis) { start[d] = ColumnOffset; count[d] = ColumnCount; }
            else                      { start[d] = Fixed[d];     count[d] = 1; }
        }
        return new Hdf5Selection(start, count);
    }

    /// <summary>The cells of the <paramref name="row"/>-th row a block read by <see cref="SelectionFor"/> holds.</summary>
    public string[] Cells(Hdf5Block block, ulong row)
    {
        if (Type.Class == Hdf5TypeClass.Compound)
        {
            long e = Index(block, row, 0);
            return [.. Enumerable.Range(0, Type.Fields.Count).Select(f => block.Format(e, f))];
        }
        if (ColumnAxis < 0) return [block.Format(Index(block, row, 0))];
        var cells = new string[ColumnCount];
        for (ulong c = 0; c < ColumnCount; c++) cells[c] = block.Format(Index(block, row, c));
        return cells;
    }

    /// <summary>The C-order element index of (row, column) in a block whose other dimensions are one wide.</summary>
    private long Index(Hdf5Block block, ulong row, ulong column)
    {
        long index = 0, stride = 1;
        for (int d = block.Shape.Count - 1; d >= 0; d--)
        {
            ulong coordinate = d == RowAxis ? row : d == ColumnAxis ? column : 0;
            index  += (long)coordinate * stride;
            stride *= (long)block.Shape[d];
        }
        return index;
    }
}
