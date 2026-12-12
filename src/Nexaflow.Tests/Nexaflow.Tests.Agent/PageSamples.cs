using Nexaflow.Features.Common;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// How a page is opened for the agent suites: its kind, and the parameters the app opens it with — a file of the shared sample corpus
/// for a viewer. A page reads what it shows on being shown, and says when it has (<see cref="IPageViewModel.IsContextReady"/>): the
/// agent is asked about what it has read.
/// </summary>
internal sealed record PageSample(string PageKind, IReadOnlyDictionary<string, string> Params);

/// <summary>
/// Every page the agent suites can open. A page kind that is not here has no tools to name yet: its <c>open:</c> key is on the
/// ratchet, and the day it is added its tools appear as keys of their own (<see cref="AgentCoverageKeys"/>).
/// </summary>
internal static class PageSamples
{
    /// <summary>The JSON page over a file of the <c>json</c> sample set.</summary>
    public static PageSample Json(string file = "object.json") => new(
        "Json",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("json", file) });

    /// <summary>One sample for each page kind the suites can open.</summary>
    public static IReadOnlyList<PageSample> All { get; } = [Json()];
}
