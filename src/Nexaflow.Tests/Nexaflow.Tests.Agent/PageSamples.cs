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

    /// <summary>The PDF reader over a file of the <c>pdf</c> sample set.</summary>
    public static PageSample Pdf(string file = "outline.pdf") => new(
        "Pdf",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("pdf", file) });

    /// <summary>The DICOM viewer over a file of the <c>dicom</c> sample set.</summary>
    public static PageSample Dicom(string file = "cine.dcm") => new(
        "Dicom",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("dicom", file) });

    /// <summary>The picture viewer over the first pictures of the <c>images</c> sample set.</summary>
    public static PageSample Images(int count = 3) => new(
        "Images",
        new Dictionary<string, string> { ["paths"] = string.Join('|', TestSampleData.Files("images").Order(StringComparer.Ordinal).Take(count)) });

    /// <summary>The Scratchpad, which opens on no file.</summary>
    public static PageSample Scratchpad() => new("Scratchpad", new Dictionary<string, string>());

    /// <summary>The file pane over a folder of the shared samples: the <c>json</c> set.</summary>
    public static PageSample FileSystem(string set = "json") => new(
        "FileSystem",
        new Dictionary<string, string> { ["mode"] = "path", ["path"] = TestSampleData.Path(set) });

    /// <summary>One sample for each page kind the suites can open.</summary>
    public static IReadOnlyList<PageSample> All { get; } = [Json(), Pdf(), Dicom(), Images(), Scratchpad(), FileSystem()];
}
