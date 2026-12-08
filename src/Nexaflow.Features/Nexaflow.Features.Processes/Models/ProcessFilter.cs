using Nexaflow.Search;

namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// What narrows the process list, and the one rule it narrows by, over the same five fields whatever drove it — name, PID,
/// company, description and image path. Most specific first: the PIDs an agent picked, then a compiled "?" query, then the
/// words typed in the box.
/// </summary>
public sealed class ProcessFilter
{
    private readonly string _text;
    private readonly SearchRequest? _query;
    private readonly IReadOnlySet<int>? _pinned;

    private ProcessFilter(string text, SearchRequest? query, IReadOnlySet<int>? pinned)
    {
        _text   = text.Trim();
        _query  = query;
        _pinned = pinned;
    }

    /// <summary>Nothing narrowing: every process.</summary>
    public static ProcessFilter None { get; } = new("", null, null);

    /// <summary>The words typed in the box, matched as a case-blind substring.</summary>
    public static ProcessFilter Typed(string text) => new(text, null, null);

    /// <summary>A "?" query, matched as the shared search parser means it.</summary>
    public static ProcessFilter Query(SearchRequest request) => new("", request, null);

    /// <summary>Exactly these processes, by PID.</summary>
    public static ProcessFilter Pinned(IReadOnlySet<int> pids) => new("", null, pids);

    /// <summary>Whether anything narrows the list.</summary>
    public bool IsActive => _pinned is not null || _query is not null || _text.Length > 0;

    public bool Matches(ProcessSample sample)
    {
        if (_pinned is not null) return _pinned.Contains(sample.Pid);
        if (_query is not null) return Fields(sample).Any(_query.Matches);
        return _text.Length == 0 || Fields(sample).Any(f => f.Contains(_text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The fields a process is searched by, in one place so a "?" query and the box can never drift apart.</summary>
    public static IEnumerable<string> Fields(ProcessSample sample)
    {
        yield return sample.Name;
        yield return sample.Pid.ToString();
        yield return sample.Company;
        yield return sample.Description;
        yield return sample.Path;
    }
}
