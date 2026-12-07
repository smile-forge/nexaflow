using Nexaflow.IO.Hdf5;

namespace Nexaflow.Features.Hdf5.Models;

/// <summary>One row of a dataset's table: where it stands, counted from 0 as HDF5 indices are, and its cells as the reader formats them.</summary>
public sealed record Hdf5TableRow(int Index, IReadOnlyList<string> Cells)
{
    /// <summary>The cell of <paramref name="column"/>, or null past the row's last — a row read for other columns, still shown while its successor is read.</summary>
    public string? this[int column] => (uint)column < (uint)Cells.Count ? Cells[column] : null;
}

/// <summary>
/// Reads a dataset's table a window at a time: a run of rows is one selection of the dataset — one hyperslab — through the slice as it
/// stood when the read was asked, so the table costs the same over ten rows or ten billion.
/// </summary>
public sealed class Hdf5TableReader(IHdf5Source source, Hdf5Object dataset)
{
    /// <summary>Up to <paramref name="maxRows"/> rows from <paramref name="fromRow"/> on, fewer where the table ends.</summary>
    public Task<IReadOnlyList<Hdf5TableRow>> ReadAsync(Hdf5SliceView view, int fromRow, int maxRows, CancellationToken ct) =>
        Task.Run<IReadOnlyList<Hdf5TableRow>>(() =>
        {
            ulong from = (ulong)Math.Max(0, fromRow);
            if (maxRows <= 0 || from >= view.RowExtent) return [];

            ulong count = Math.Min((ulong)maxRows, view.RowExtent - from);
            var block = source.ReadBlock(dataset.Path, view.SelectionFor(from, count), ct);
            var rows = new Hdf5TableRow[count];
            for (ulong r = 0; r < count; r++)
            {
                ct.ThrowIfCancellationRequested();
                rows[r] = new Hdf5TableRow((int)Math.Min(from + r, int.MaxValue), view.Cells(block, r));
            }
            return rows;
        }, ct);
}
