using Nexaflow.Elevation.Contracts;
using Nexaflow.Search;

namespace Nexaflow.Features.SystemInfo.Models;

/// <summary>
/// The Windows services the page lists: every row the last gather read, what the filter box and <c>?</c> narrow them to,
/// how a person or a tool names one, and what the list says about the machine to the AI.
/// </summary>
public sealed class ServiceList
{
    private List<ServiceRow> _rows = [];

    /// <summary>What the box and a search narrow the list to, by service name or display name.</summary>
    public NamedRowFilter<ServiceRow> Filter { get; } = new(r => r.Name, r => [r.Name, r.DisplayName]);

    /// <summary>Every service the last gather read, in its order.</summary>
    public IReadOnlyList<ServiceRow> All => _rows;

    /// <summary>Takes the rows a gather read in place of the last ones.</summary>
    public void Replace(IEnumerable<ServiceRow> rows) => _rows = [.. rows];

    /// <summary>The rows the filter keeps, in order.</summary>
    public IReadOnlyList<ServiceRow> Visible() => [.. _rows.Where(Filter.Keeps)];

    /// <summary>The rows <paramref name="query"/> matches by name or display name.</summary>
    public IReadOnlyList<ServiceRow> Matching(SearchRequest query) => [.. _rows.Where(r => Filter.Hits(query, r))];

    /// <summary>How many of the rows <paramref name="names"/> names.</summary>
    public int CountNamed(IReadOnlySet<string> names) => _rows.Count(r => Filter.IsNamed(names, r));

    /// <summary>
    /// The service a person or a tool means by <paramref name="nameOrDisplay"/>: its service name, else its display name,
    /// else the first whose display name contains it.
    /// </summary>
    public ServiceRow? Find(string nameOrDisplay)
    {
        var q = nameOrDisplay.Trim();
        return _rows.FirstOrDefault(s => s.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? _rows.FirstOrDefault(s => s.DisplayName.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? _rows.FirstOrDefault(s => s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What the list tells the AI about <paramref name="machineName"/>'s services, and how it may act on them.</summary>
    public string Describe(string machineName)
    {
        var running = _rows.Count(s => s.Status == "Running");
        var stopped = _rows.Count(s => s.Status == "Stopped");
        var auto    = _rows.Count(s => s.StartMode is ServiceStartModes.Automatic or ServiceStartModes.AutomaticDelayed);
        return $"Windows Services on {machineName}: {_rows.Count} services — {running} running, {stopped} stopped, " +
               $"{auto} automatic-start. Use the service tools to query specifics or to start / stop / restart / change " +
               $"the startup type of a service (each change requires admin approval via a UAC prompt).";
    }
}
