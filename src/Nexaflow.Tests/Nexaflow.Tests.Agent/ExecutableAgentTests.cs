using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nexaflow.Features.Executable.ViewModels;
using Nexaflow.Session.Services;
using NSubstitute;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the executable inspector, on a program this build made, which is read and never run: what the model is told of it, and what it can do there — go to a section, read it
/// whole, work the import graph, extract the resources and scan the file — as the person's own controls do.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("executable-ai-context")]
public class ExecutableAgentTests
{
    private static ExecutableViewModel ModelOf(OpenedPage page) => (ExecutableViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Executable")]
    public void TheModelIsToldWhatTheProgramIs() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A library."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "Nexaflow.Tests.Fixtures.dll");
        Assert.IsFalse(page.Context.Contains("still loading"), "the page is asked of once it has read the file");
        CollectionAssert.AreEquivalent(new[] { "search_page", "show_search_results", "show_section", "read_section", "show_dependency", "extract_resources", "scan_with_antivirus" },
                                       page.Tools.Select(tool => tool.Name).ToArray(), "the inspector's own tools: the page can be searched, gone through, read and worked");
    });

    [TestMethod]
    [AgentCovers("context:Executable")]
    public void TheModelIsToldWhyAFileThatIsNotAProgramCouldNotBeRead() => UiTurns.OnUi(async () =>
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, "notes.exe");
        File.WriteAllText(path, "These are notes, not a program.");
        using var page = await OpenedPage.OpenAsync(new PageSample("Executable", new Dictionary<string, string> { ["path"] = path }));

        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("Not a program."));

        Assert.IsFalse(string.IsNullOrWhiteSpace(ModelOf(page).LoadError));
        StringAssert.Contains(asked.Instructions(), $"notes.exe: {ModelOf(page).LoadError}");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/search_page")]
    public void SearchPage_GivesTheModelRowsOfTheReport_AndLeavesWhatTheUserSeesAlone() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Machine" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "Machine");
        Assert.IsFalse(run.AnswerToStep(0).Contains("No matches"));
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/show_search_results")]
    public void ShowSearchResults_MarksForTheUserTheRowsTheModelKept() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Machine"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(.+?)(?= \||\n|$)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the machine.", model);

        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.AreEqual(1, ModelOf(page).SearchMatchCount);
    });

    // ── Going to a section and reading it ─────────────────────────────────────

    private static readonly (string Rail, string Section)[] Rail =
    [
        ("Executable_Tab_Overview", "overview"), ("Executable_Tab_ImportsExports", "imports_exports"), ("Executable_Tab_Dependencies", "dependencies"),
        ("Executable_Tab_Resources", "resources"), ("Executable_Tab_Manifest", "manifest"), ("Executable_Tab_Dotnet", "dotnet"),
        ("Executable_Tab_Strings", "strings"), ("Executable_Tab_Analysis", "analysis"),
    ];

    [TestMethod]
    [AgentCovers("tool:Executable/show_section")]
    [AgentCovers("action:Executable/Executable_Tab_Overview")]
    [AgentCovers("action:Executable/Executable_Tab_ImportsExports")]
    [AgentCovers("action:Executable/Executable_Tab_Dependencies")]
    [AgentCovers("action:Executable/Executable_Tab_Resources")]
    [AgentCovers("action:Executable/Executable_Tab_Manifest")]
    [AgentCovers("action:Executable/Executable_Tab_Dotnet")]
    [AgentCovers("action:Executable/Executable_Tab_Strings")]
    [AgentCovers("action:Executable/Executable_Tab_Analysis")]
    [CoversNode("executable-ai-act-show-section")]
    public void ShowSection_LeavesThePageAsTheRailsTabsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Executable());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Executable());

        foreach (var (rail, section) in Rail.Reverse())
        {
            byHand.Named<TabItem>(rail).IsSelected = true;
            byHand.Settle();
            var run = await byAgent.CalledAsync("show_section", new JsonObject { ["section"] = section });

            run.AssertCalledOnce("show_section");
            Assert.AreEqual(ModelOf(byHand).SelectedSection, ModelOf(byAgent).SelectedSection, rail);
            Assert.AreEqual(byHand.Named<TabItem>(rail).IsSelected, byAgent.Named<TabItem>(rail).IsSelected, $"{rail} is the tab chosen");
            Assert.IsTrue(byAgent.Named<TabItem>(rail).IsSelected);
            Assert.AreEqual(byHand.Context, byAgent.Context);
        }

        var unknown = await byAgent.CalledAsync("show_section", new JsonObject { ["section"] = "elsewhere" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown section");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/show_section")]
    [AgentCovers("action:Executable/Executable_RescanStrings")]
    [AgentCovers("action:Executable/Executable_StringLength")]
    [CoversNode("executable-ai-act-show-section")]
    public void ShowSection_SweepsForStringsOfTheLengthAsTheBoxAndRescanDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Executable());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Executable());

        byHand.Named<TabItem>("Executable_Tab_Strings").IsSelected = true;
        byHand.Settle();
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).StringsLoading && ModelOf(byHand).StringRows.Count > 0, "the first sweep lands");
        byHand.TypeInto("Executable_StringLength", "12");
        byHand.Press("Executable_RescanStrings");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).StringsLoading && ModelOf(byHand).StringSummary.Length > 0, "the rescan lands");

        await byAgent.CalledAsync("show_section", new JsonObject { ["section"] = "strings" });
        await byAgent.SettleUntilAsync(() => !ModelOf(byAgent).StringsLoading && ModelOf(byAgent).StringRows.Count > 0, "the first sweep lands");
        var run = await byAgent.CalledAsync("show_section", new JsonObject { ["section"] = "strings", ["min_length"] = 12 });
        await byAgent.SettleUntilAsync(() => !ModelOf(byAgent).StringsLoading && ModelOf(byAgent).StringSummary.Length > 0, "the rescan lands");

        run.AssertCalledOnce("show_section");
        Assert.AreEqual(12, ModelOf(byHand).MinimumStringLength);
        Assert.AreEqual(ModelOf(byHand).MinimumStringLength, ModelOf(byAgent).MinimumStringLength);
        Assert.AreEqual(ModelOf(byHand).StringRows.Count, ModelOf(byAgent).StringRows.Count);
        Assert.AreEqual(ModelOf(byHand).StringSummary, ModelOf(byAgent).StringSummary);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Executable/show_section")]
    [AgentCovers("action:Executable/Executable_RawManifest")]
    [CoversNode("executable-ai-act-show-section")]
    public void ShowSection_ShowsTheManifestAsWrittenAsTheRawToggleDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Executable());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Executable());

        byHand.Named<TabItem>("Executable_Tab_Manifest").IsSelected = true;
        byHand.Toggle("Executable_RawManifest");
        var run = await byAgent.CalledAsync("show_section", new JsonObject { ["section"] = "manifest", ["raw_manifest"] = true });

        run.AssertCalledOnce("show_section");
        Assert.IsTrue(ModelOf(byHand).ShowRawManifest);
        Assert.AreEqual(ModelOf(byHand).ShowRawManifest, ModelOf(byAgent).ShowRawManifest);
        Assert.AreEqual(ModelOf(byHand).SelectedSection, ModelOf(byAgent).SelectedSection);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Executable/read_section")]
    [CoversNode("executable-ai-act-read-section")]
    public void ReadSection_GivesTheModelWhatASectionHolds_WithoutMovingTheUsersView() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var context = page.Context;

        var overview = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = "overview" });
        StringAssert.Contains(overview, "Machine");



        var strings = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = "strings", ["filter"] = "Nexaflow", ["limit"] = 5 });
        StringAssert.Contains(strings, "Nexaflow", StringComparison.OrdinalIgnoreCase);



        var dotnet = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = ".NET" });
        StringAssert.Contains(dotnet, "Nexaflow.Tests.Fixtures");

        var analysis = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = "analysis" });
        StringAssert.Contains(analysis, "Entropy");

        Assert.AreEqual(ExecutableViewModel.Sections.Overview, ModelOf(page).SelectedSection, "reading is not going there");
        Assert.AreEqual(context, page.Context);
        var unknown = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = "elsewhere" });
        StringAssert.Contains(unknown, "Unknown section");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/read_section")]
    [CoversNode("executable-ai-act-read-section")]
    public void ReadSection_WorksOutWhatTheTabsWouldHaveToldTheModel_OfAProgramThatImports() => AgentTest.OnUi(ProgramThatImports(), async page =>
    {
        var imports = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = "imports", ["filter"] = "kernel32" });
        StringAssert.Contains(imports, "kernel32", StringComparison.OrdinalIgnoreCase);

        var dependencies = await page.AnsweredAsync("read_section", new JsonObject { ["section"] = "dependencies", ["module"] = "kernel32.dll" });
        StringAssert.Contains(dependencies, "kernel32.dll", StringComparison.OrdinalIgnoreCase);
        Assert.AreEqual(ExecutableViewModel.Sections.Overview, ModelOf(page).SelectedSection, "reading is not going there");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/show_dependency")]
    [AgentCovers("action:Executable/Executable_CollapseDependencies")]
    [AgentCovers("action:Executable/Executable_DependencyDetailImportsLink")]
    [CoversNode("executable-ai-act-show-dependency")]
    public void ShowDependency_PicksAndOpensModulesAsTheDependenciesTabDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(ProgramThatImports());
        using var byAgent = await OpenedPage.OpenAsync(ProgramThatImports());

        byHand.Named<TabItem>("Executable_Tab_Dependencies").IsSelected = true;
        await byHand.SettleUntilAsync(() => ModelOf(byHand).DependencyNodes.Count > 0, "the graph is walked");
        var module = ModelOf(byHand).DependencyNodes[0].Children.First().Label.TrimStart('+', ' ');

        var picked = await byAgent.CalledAsync("show_dependency", new JsonObject { ["module"] = module });
        picked.AssertCalledOnce("show_dependency");
        ModelOf(byHand).SelectDependency(module);
        byHand.Settle();
        Assert.AreEqual(ModelOf(byHand).SelectedDependencyName, ModelOf(byAgent).SelectedDependencyName);
        Assert.AreEqual(ExecutableViewModel.Sections.Dependencies, ModelOf(byAgent).SelectedSection);

        var unknown = await byAgent.CalledAsync("show_dependency", new JsonObject { ["module"] = "no-such-module.dll" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No module named");

        // Closing it all back up, as the button does.
        byHand.Press("Executable_CollapseDependencies");
        var collapsed = await byAgent.CalledAsync("show_dependency", new JsonObject { ["collapse_all"] = true });
        collapsed.AssertCalledOnce("show_dependency");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).DependencyNodes.Count > 0, "the first level is walked again");
        Assert.AreEqual(ModelOf(byHand).DependencyNodes.Count, ModelOf(byAgent).DependencyNodes.Count);
        Assert.AreEqual(ModelOf(byHand).DependencySummary, ModelOf(byAgent).DependencySummary);
        Assert.IsFalse(ModelOf(byAgent).HasDependencySelection, "collapsing lets go of the pick");

        // The detail's link to the imports tab, with the file itself picked.
        ModelOf(byHand).SelectDependency(ModelOf(byHand).FileName);
        ModelOf(byAgent).SelectDependency(ModelOf(byAgent).FileName);
        byHand.Settle();
        byHand.Press("Executable_DependencyDetailImportsLink");
        await byAgent.CalledAsync("show_section", new JsonObject { ["section"] = "imports_exports" });
        Assert.AreEqual(ExecutableViewModel.Sections.ImportsExports, ModelOf(byHand).SelectedSection);
        Assert.AreEqual(ModelOf(byHand).SelectedSection, ModelOf(byAgent).SelectedSection);
    });

    [TestMethod]
    [AgentCovers("tool:Executable/extract_resources")]
    [AgentCovers("action:Executable/Executable_ExtractAllResources")]
    [CoversNode("executable-ai-act-extract-resources")]
    public void ExtractResources_WritesWhatTheButtonWrites_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var byHandFolder  = TestTemp.CreateSubdirectory("resources-hand-").FullName;
        var byAgentFolder = TestTemp.CreateSubdirectory("resources-agent-").FullName;
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickFolderAsync(default, default!, default, default).ReturnsForAnyArgs(Task.FromResult<string?>(byHandFolder));
        var (runtime, _) = AgentTest.Windowed(pickers: pickers);
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Executable(), runtime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Executable());

        await byHand.SettleUntilAsync(() => ModelOf(byHand).ResourceNodes.Count > 0, "the resources are read");
        byHand.Named<TabItem>("Executable_Tab_Resources").IsSelected = true;
        byHand.Press("Executable_ExtractAllResources");
        await byHand.SettleUntilAsync(() => Directory.EnumerateFiles(byHandFolder, "*", SearchOption.AllDirectories).Any(), "the button writes the resources");

        var write = new JsonObject { ["folder"] = byAgentFolder };
        await byAgent.CalledAsync("extract_resources", write, approver: AgentTest.Declining());
        Assert.IsFalse(Directory.EnumerateFiles(byAgentFolder, "*", SearchOption.AllDirectories).Any(), "a declined extraction writes nothing");

        var run = await byAgent.CalledAsync("extract_resources", (JsonObject)write.DeepClone());

        run.AssertCalledOnce("extract_resources");
        Assert.AreEqual(1, run.Approver.BatchRequests, "writing files is put to the user first");
        Func<string, string[]> written = folder => [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file)).Order()];
        CollectionAssert.AreEqual(written(byHandFolder), written(byAgentFolder), "the same files as the button writes");

        var missing = await byAgent.CalledAsync("extract_resources", new JsonObject { ["folder"] = Path.Combine(byAgentFolder, "nowhere") });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no folder");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/scan_with_antivirus")]
    [AgentCovers("action:Executable/Executable_ScanButton")]
    [CoversNode("executable-ai-act-scan-with-antivirus")]
    public void ScanWithAntivirus_SaysWhatTheScanButtonSays() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Executable());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Executable());

        byHand.Named<TabItem>("Executable_Tab_Analysis").IsSelected = true;
        await byHand.SettleUntilAsync(() => byHand.View.GetVisualDescendants().OfType<Button>().Any(button => AutomationProperties.GetAutomationId(button) == "Executable_ScanButton"),
                                      "the analysis tab is drawn");
        byHand.Press("Executable_ScanButton");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).ScanRunning && ModelOf(byHand).ScanResult is { Length: > 0 }, "the scan is answered");
        var run = await byAgent.CalledAsync("scan_with_antivirus");

        run.AssertCalledOnce("scan_with_antivirus");
        Assert.AreEqual(0, run.Approver.BatchRequests, "a scan changes nothing, so it is not asked about");
        Assert.AreEqual(ModelOf(byHand).ScanResult, ModelOf(byAgent).ScanResult);
        StringAssert.Contains(run.AnswerToStep(0), ModelOf(byAgent).ScanResult!);
    });

    /// <summary>A program that imports from others: the app host this suite runs as. The default sample is a library of IL alone, which imports nothing.</summary>
    private static PageSample ProgramThatImports() => new("Executable", new Dictionary<string, string> { ["path"] = Environment.ProcessPath! });
}
