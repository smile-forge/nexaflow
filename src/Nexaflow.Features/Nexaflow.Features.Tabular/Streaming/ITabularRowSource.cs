using Nexaflow.IO.Common;

namespace Nexaflow.Features.Tabular.Streaming;

/// <summary>
/// Where the table page reads its rows: a window of rows at a time, as any <see cref="IRowSource"/> gives them, and — in one pass over the
/// file — every row a filter lets through, so the grid can list just those.
/// </summary>
public interface ITabularRowSource : IRowSource
{
    /// <summary>
    /// Finds, in file order, every row <paramref name="filter"/> lets through, handing their indices to <paramref name="found"/> in batches as
    /// they are found — on whatever thread reads the file. Stops quietly when <paramref name="ct"/> is cancelled.
    /// </summary>
    Task FindAsync(RowFilter filter, Action<IReadOnlyList<int>> found, CancellationToken ct);
}
