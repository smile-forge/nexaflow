namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// How the process list is ordered: by one column, one way, with the PID breaking ties so the order is total and rows never swap
/// places between two samples that read the same. A column is named by its <see cref="ProcessSample"/> property.
/// </summary>
public sealed record ProcessOrder(string Column, bool Ascending)
{
    /// <summary>The order the page opens in: the busiest first.</summary>
    public static ProcessOrder Default { get; } = new(nameof(ProcessSample.CpuPercent), Ascending: false);

    /// <summary>
    /// The order after a click on <paramref name="column"/>: the other way round when it is already the column, else that column
    /// in its own natural way — words A to Z, numbers biggest first.
    /// </summary>
    public ProcessOrder By(string column) =>
        column == Column ? this with { Ascending = !Ascending } : new ProcessOrder(column, ReadsAscending(column));

    /// <summary>Whether <paramref name="column"/> holds words, which read better A to Z, rather than amounts.</summary>
    public static bool ReadsAscending(string column) =>
        column is nameof(ProcessSample.Name) or nameof(ProcessSample.Description) or nameof(ProcessSample.Company);

    public int Compare(ProcessSample a, ProcessSample b)
    {
        var c = Column switch
        {
            nameof(ProcessSample.CpuPercent)   => a.CpuPercent.CompareTo(b.CpuPercent),
            nameof(ProcessSample.PrivateBytes) => a.PrivateBytes.CompareTo(b.PrivateBytes),
            nameof(ProcessSample.WorkingSet)   => a.WorkingSet.CompareTo(b.WorkingSet),
            nameof(ProcessSample.Pid)          => a.Pid.CompareTo(b.Pid),
            nameof(ProcessSample.Description)  => string.Compare(a.Description, b.Description, StringComparison.OrdinalIgnoreCase),
            nameof(ProcessSample.Company)      => string.Compare(a.Company, b.Company, StringComparison.OrdinalIgnoreCase),
            _                                  => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
        };
        if (c == 0) c = a.Pid.CompareTo(b.Pid);
        return Ascending ? c : -c;
    }
}
