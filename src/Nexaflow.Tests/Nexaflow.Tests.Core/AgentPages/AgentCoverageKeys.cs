using System.Xml.Linq;

using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.AgentPages;

/// <summary>
/// The keys the agent tests must cover, made from the code and never written by hand:
/// <list type="bullet">
/// <item><c>context:&lt;PageKind&gt;</c> — for every page the feature manager can open: what the model is told of it.</item>
/// <item><c>open:&lt;PageKind&gt;</c> — for every page: the suites can open it (<see cref="PageSamples"/>), which is how its tools are known.</item>
/// <item><c>tool:&lt;PageKind&gt;/&lt;tool&gt;</c> — for every tool an opened page offers the model, the search a searchable page gets included.</item>
/// <item><c>open:viewlet:&lt;Type&gt;</c> — for every viewlet that gives the model a surface of its own.</item>
/// <item><c>tool:standing/&lt;tool&gt;</c> — for every tool the features offer on every page.</item>
/// <item><c>action:&lt;Feature&gt;/&lt;AutomationId&gt;</c> — for every button a feature's views carry: what a user can do.</item>
/// </list>
/// </summary>
internal static class AgentCoverageKeys
{
    /// <summary>The page kinds' keys, and the tools of every page the suites can open. Opens pages: on the suite's UI thread.</summary>
    public static async Task<IReadOnlySet<string>> OfPagesAsync()
    {
        var runtime = TestRuntimes.Unstarted();
        var keys    = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (kind, _) in runtime.FeatureManager.GetPageCatalog(runtime))
        {
            keys.Add("context:" + kind);
            keys.Add("open:" + kind);
        }

        foreach (var sample in PageSamples.All)
        {
            using var page = await OpenedPage.OpenAsync(sample);
            foreach (var tool in page.Tools) keys.Add($"tool:{sample.PageKind}/{tool.Name}");
        }

        foreach (var viewlet in runtime.FeatureManager.Catalog.TypesImplementing<IViewletAiSurface>())
            keys.Add("open:viewlet:" + viewlet.Name);
        foreach (var tool in runtime.FeatureManager.GetStandingClientTools(runtime))
            keys.Add("tool:standing/" + tool.Name);
        return keys;
    }

    /// <summary>The pages the suites can open: what needs no test to say it is covered.</summary>
    public static IReadOnlySet<string> Opened() => PageSamples.All.Select(sample => "open:" + sample.PageKind).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Every button of a feature's views that carries an <c>AutomationProperties.AutomationId</c>, as <c>action:Feature/Id</c> — the
    /// controls NXUI001 holds to an id, which is what a person can press. One that is another control's template is that control's, not
    /// an action of the feature; an id given by a binding is a value of the run, not a name.
    /// </summary>
    public static IReadOnlySet<string> OfActions()
    {
        var features = Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Features");
        var keys     = new HashSet<string>(StringComparer.Ordinal);

        foreach (var view in Directory.EnumerateFiles(features, "*.axaml", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(features, view).Replace('\\', '/');
            if (relative.Contains("/obj/") || relative.Contains("/bin/")) continue;

            var feature = relative[..relative.IndexOf('/')].Replace("Nexaflow.Features.", "");
            foreach (var button in XDocument.Load(view).Descendants().Where(IsButton))
            {
                var id = button.Attribute("AutomationProperties.AutomationId")?.Value.Trim();
                if (!string.IsNullOrEmpty(id) && !id.StartsWith('{')) keys.Add($"action:{feature}/{id}");
            }
        }
        return keys;
    }

    private static bool IsButton(XElement element) =>
        element.Name.LocalName.EndsWith("Button", StringComparison.Ordinal)
        && element.Name.LocalName.IndexOf('.') < 0
        && !element.Ancestors().Any(ancestor => ancestor.Name.LocalName is "ControlTemplate" or "ControlTheme");
}
