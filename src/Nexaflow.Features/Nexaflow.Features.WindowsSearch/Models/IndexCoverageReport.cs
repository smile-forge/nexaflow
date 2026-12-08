using Nexaflow.Features.WindowsSearch.Services;

namespace Nexaflow.Features.WindowsSearch.Models;

/// <summary>
/// What the assistant is told about how Windows indexes a folder: a verdict, and the crawl-scope rules behind it. The rules
/// ARE the explanation — a verdict on its own only restates what the user already saw.
/// </summary>
/// <param name="Summary">The verdict, in one sentence.</param>
/// <param name="Detail">The verdict with every crawl-scope rule that bears on the folder.</param>
public sealed record IndexCoverageReport(string Summary, string Detail)
{
    public static IndexCoverageReport For(string path, IndexCoverageKind coverage, IReadOnlyCollection<IndexScopeRule> rules)
    {
        var summary = coverage switch
        {
            IndexCoverageKind.Full    => $"'{path}' is fully indexed.",
            IndexCoverageKind.Partial => $"'{path}' is indexed, but part of it is excluded.",
            IndexCoverageKind.None    => $"'{path}' is not indexed by Windows.",
            _                         => $"Windows Search could not be asked about '{path}'.",
        };

        var detail = rules.Count == 0
            ? "No crawl-scope rule mentions this path, so it is covered (or not) by the indexer's defaults."
            : string.Join("\n", rules.Select(r => "  " + r));

        return new IndexCoverageReport(summary, $"{summary}\n\nCrawl-scope rules affecting it:\n{detail}");
    }
}
