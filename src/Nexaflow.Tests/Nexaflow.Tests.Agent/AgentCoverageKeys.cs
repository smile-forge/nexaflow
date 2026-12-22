using NSubstitute;

using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Assistant.FilePages;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The keys the agent tests must cover, made from the code and never written by hand:
/// <list type="bullet">
/// <item><c>context:&lt;PageKind&gt;</c> — for every page the feature manager can open: what the model is told of it.</item>
/// <item><c>open:&lt;PageKind&gt;</c> — for every page: the suites can open it (<see cref="PageSamples"/>), which is how its tools are known.</item>
/// <item><c>tool:&lt;PageKind&gt;/&lt;tool&gt;</c> — for every tool an opened page offers the model, the search a searchable page gets included.</item>
/// <item><c>open:viewlet:&lt;Type&gt;</c> — for every viewlet that gives the model a surface of its own, by its view-model: the suites can
/// show it over a folder (<see cref="PageSamples.Viewlets"/>).</item>
/// <item><c>tool:viewlet:&lt;Type&gt;/&lt;tool&gt;</c> — for every tool a shown viewlet adds to the file pane.</item>
/// <item><c>tool:standing/&lt;tool&gt;</c> — for every tool the features offer on every page.</item>
/// <item><c>tool:shell/&lt;tool&gt;</c> — for every tool the workspace offers on every page: the shell's, what it can make, what it can work through.</item>
/// <item><c>tool:files/&lt;tool&gt;</c> — for every tool a run is given on a page whose files it works on through their own pages (<see cref="RunPages"/>).</item>
/// <item><c>action:&lt;Owner&gt;/&lt;AutomationId&gt;</c> — for every id the views declare (<see cref="AutomationIdInventory"/>), the owner the feature or library
/// whose view declares it: what a user can reach, which is the actions among them.</item>
/// </list>
/// </summary>
internal static class AgentCoverageKeys
{
    /// <summary>
    /// The page kinds' keys, and the tools of every page the suites can open, each tool's key with the assembly that offers it — the
    /// page's feature, the viewlet's, the standing tools' source's. Opens each page in a turn of its own on the suite's UI thread, so a page
    /// is given as long as one is in any test; made once a run, and asked for from the test's own thread.
    /// </summary>
    public static AgentToolInventory OfPages() => _inventory ??= Inventory();

    private static AgentToolInventory? _inventory;

    private static AgentToolInventory Inventory()
    {
        var keys       = new HashSet<string>(StringComparer.Ordinal);
        var assemblies = new Dictionary<string, string>(StringComparer.Ordinal);

        void Offered(string key, object owner)
        {
            keys.Add(key);
            assemblies[key] = owner.GetType().Assembly.GetName().Name!;
        }

        foreach (var sample in PageSamples.All)
            UiTurns.OnUi(async () =>
            {
                using var page = await OpenedPage.OpenAsync(sample);
                foreach (var tool in page.Tools) Offered($"tool:{sample.PageKind}/{tool.Name}", page.ViewModel);
            });

        foreach (var sample in PageSamples.Viewlets)
            UiTurns.OnUi(async () =>
            {
                using var page = await OpenedPage.OpenAsync(sample);
                var viewlet = page.Viewlet(sample.Viewlet!);
                foreach (var tool in viewlet.GetClientTools()) Offered($"tool:viewlet:{sample.Viewlet}/{tool.Name}", viewlet);
            });

        UiTurns.Run(() =>
        {
            var runtime = TestRuntimes.Unstarted();
            foreach (var (kind, _) in runtime.FeatureManager.GetPageCatalog(runtime))
            {
                keys.Add("context:" + kind);
                keys.Add("open:" + kind);
            }

            foreach (var viewlet in runtime.FeatureManager.Catalog.TypesImplementing<IViewletAiSurface>())
                keys.Add("open:viewlet:" + viewlet.Name);
            var standing = runtime.FeatureManager.Catalog.TypesImplementing<IStandingClientTools>();
            foreach (var source in runtime.FeatureManager.Injector.Instantiate<IStandingClientTools>(standing, runtime))
                foreach (var tool in source.Tools) Offered("tool:standing/" + tool.Name, source);
            foreach (var tool in OfferedOnEveryPage())
                Offered("tool:shell/" + tool.Name, tool);
            foreach (var tool in new RunPages(Substitute.For<IFilePageSource>(), _ => null, _ => null, _ => { }, _ => [], _ => StringComparison.Ordinal).Tools)
                Offered("tool:files/" + tool.Name, tool);
        });
        return new AgentToolInventory(keys, assemblies);
    }

    /// <summary>The pages the suites can open, and the viewlets: what needs no test to say it is covered.</summary>
    public static IReadOnlySet<string> Opened() =>
        PageSamples.All.Select(sample => "open:" + sample.PageKind)
                   .Concat(PageSamples.Viewlets.Select(sample => "open:viewlet:" + sample.Viewlet))
                   .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Every id the views declare (<see cref="AutomationIdInventory"/>, the inventory the journeys' guard holds its list against), as
    /// <c>action:Owner/Id</c> — the owner being the feature whose project holds the view, or the library for another's.
    /// </summary>
    public static IReadOnlySet<string> OfActions() =>
        AutomationIdInventory.Declared(TestSampleData.RepoRoot)
                             .Select(declared => $"action:{OwnerOf(declared.Value)}/{declared.Key}")
                             .ToHashSet(StringComparer.Ordinal);

    /// <summary>The feature, or the library, a view belongs to: <c>src/Nexaflow.Features/Nexaflow.Features.Json/…</c> is Json; <c>src/Nexaflow.Shell/…</c> is Shell.</summary>
    private static string OwnerOf(string view)
    {
        var segments = view.Split('/');
        return segments[1] == "Nexaflow.Features"
            ? segments[2]["Nexaflow.Features.".Length..]
            : segments[1]["Nexaflow.".Length..];
    }

    /// <summary>
    /// The tools the workspace offers on every page — the shell's, what it can make, what it can work through — of a workspace in which every
    /// ability has a model, so what is offered only where one is configured is here too. Asked of the assistant that offers them.
    /// </summary>
    private static IReadOnlyList<IClientTool> OfferedOnEveryPage()
    {
        var everything = Substitute.For([typeof(ILlmProvider), typeof(IImageGenerationProvider), typeof(ITextToSpeechProvider), typeof(IVideoGenerationProvider)], []);
        ((ILlmProvider)everything).IsAvailable.Returns(true);
        ((IImageGenerationProvider)everything).MaxSources.Returns(1);

        var service = TestRuntimes.Unstarted().AiService;
        service.Register("c1", (ILlmProvider)everything);
        var assignments = new Dictionary<string, AbilityChain>();
        foreach (var ability in Enum.GetValues<AiAbility>()) assignments[ability.ToString()] = AbilityChain.Of("c1");
        service.LoadAbilityConfig(new AiConfig { Columns = [new ProviderModelPair { Id = "c1", ProviderName = "fake", Model = "m" }], Assignments = assignments });
        return service.WorkspaceTools(PathScope.None);
    }

}

/// <summary>
/// Every key the agent tests must cover that <see cref="AgentCoverageKeys.OfPages"/> makes, and for each <c>tool:</c> key the
/// assembly that offers the tool — what ties a proved tool to the feature the product tree names it under.
/// </summary>
internal sealed record AgentToolInventory(IReadOnlySet<string> Keys, IReadOnlyDictionary<string, string> ToolAssemblies);
