using Nexaflow.Features.Common;
using Nexaflow.Features.Json.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.AgentPages;

/// <summary>
/// How a page is opened for the agent suites: its kind, the parameters the app opens it with — a file of the shared sample corpus
/// for a viewer — and what says its content has been read, since a page reads on being shown and the agent is asked about what it
/// has read.
/// </summary>
internal sealed record PageSample(string PageKind, IReadOnlyDictionary<string, string> Params, Func<IPageViewModel, bool> IsRead);

/// <summary>
/// Every page the agent suites can open. A page kind that is not here has no tools to name yet: its <c>open:</c> key is on the
/// ratchet, and the day it is added its tools appear as keys of their own (<see cref="AgentCoverageKeys"/>).
/// </summary>
internal static class PageSamples
{
    /// <summary>The JSON page over a file of the <c>json</c> sample set.</summary>
    public static PageSample Json(string file = "object.json") => new(
        "Json",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("json", file) },
        model => model is JsonViewModel { Root: not null, IsLoading: false });

    /// <summary>One sample for each page kind the suites can open.</summary>
    public static IReadOnlyList<PageSample> All { get; } = [Json()];
}
