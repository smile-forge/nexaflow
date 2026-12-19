using System.Text.Json.Nodes;

using Nexaflow.Features.WindowsApps.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the installed-apps page, over two made-up programs (<see cref="FakeApps"/>): what the model is told of them, what each
/// read answers, and the search. The page offers no tool that uninstalls, modifies or starts anything.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("windowsapps-ai-act")]
public class WindowsAppsAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    private static WindowsAppsViewModel Model(OpenedPage page) => (WindowsAppsViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:WindowsApps")]
    [CoversNode("windowsapps-ai-context")]
    public void TheModelIsToldWhatIsInstalled_AndWhatIsSelected() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var asked = await page.AskAsync("What is installed?", ModelPlays.Answering("Two things."));

        StringAssert.Contains(asked.Instructions(), "2 installed applications: Contoso Studio, Fabrikam Reader");

        Model(page).SetSelection([Model(page).Apps.Single(app => app.Name == "Contoso Studio")]);

        StringAssert.Contains(page.Context, "1 selected");
        StringAssert.Contains(page.Context, "Contoso Studio 7.1.0 — Contoso Ltd");
        Assert.IsFalse(page.Context.Contains("Fabrikam"));
    });

    [TestMethod]
    [AgentCovers("context:WindowsApps")]
    [CoversNode("windowsapps-ai-context")]
    public void TheModelIsToldTheScanFailed_NotThatNothingIsInstalled() => OnUi(PageSamples.WindowsApps(new FakeApps { Fails = true }), async page =>
    {
        StringAssert.Contains(page.Context, "the scan failed");

        var run = await page.CalledAsync("list_installed_applications");

        StringAssert.Contains(run.AnswerToStep(0), "the scan failed");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/get_application_details")]
    [CoversNode("windowsapps-ai-act-get-application-details")]
    public void GetApplicationDetails_FindsByPartOfAName() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var run = await page.CalledAsync("get_application_details", new JsonObject { ["name"] = "studio" });

        run.AssertCalledOnce("get_application_details");
        StringAssert.Contains(run.AnswerToStep(0), "Publisher: Contoso Ltd");
        StringAssert.Contains(run.AnswerToStep(0), "Version: 7.1.0");

        var missing = await page.CalledAsync("get_application_details", new JsonObject { ["name"] = "Northwind" });

        StringAssert.Contains(missing.AnswerToStep(0), "No installed application matches 'Northwind'.");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/list_installed_applications")]
    [CoversNode("windowsapps-ai-act-list-installed-applications")]
    public void ListInstalledApplications_NamesEveryOne_WhateverIsSelected() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        Model(page).SetSelection([Model(page).Apps[0]]);

        var run = await page.CalledAsync("list_installed_applications");

        run.AssertCalledOnce("list_installed_applications");
        StringAssert.Contains(run.AnswerToStep(0), "Contoso Studio");
        StringAssert.Contains(run.AnswerToStep(0), "Fabrikam Reader");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/refresh_applications")]
    [AgentCovers("action:WindowsApps/WindowsApps_Refresh")]
    [CoversNode("windowsapps-ai-act-refresh-applications")]
    public void RefreshApplications_ScansAgain_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var byHandApps = new FakeApps();
        var byToolApps = new FakeApps();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.WindowsApps(byHandApps));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.WindowsApps(byToolApps));
        byHandApps.Later.Add(new() { Name = "Northwind Notes", Version = "1.0" });
        byToolApps.Later.Add(new() { Name = "Northwind Notes", Version = "1.0" });
        Assert.IsFalse(Model(byTool).Apps.Any(app => app.Name == "Northwind Notes"), "the page still lists what it scanned before the install");

        byHand.Press("WindowsApps_Refresh");
        await byHand.SettleUntilAsync(() => Model(byHand).Apps.Any(app => app.Name == "Northwind Notes"), "the button scans again");

        var run = await byTool.CalledAsync("refresh_applications");

        run.AssertCalledOnce("refresh_applications");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        CollectionAssert.AreEqual(Model(byHand).Apps.Select(app => app.Name).ToArray(), Model(byTool).Apps.Select(app => app.Name).ToArray());
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/search_page")]
    public void SearchPage_FindsByName_AndNarrowsNothing() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Reader" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "id=Fabrikam Reader");
        Assert.AreEqual(2, Model(page).Rows.Count, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsApps/show_search_results")]
    public void ShowSearchResults_NarrowsTheListToTheOnesChosen() => OnUi(PageSamples.WindowsApps(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Contoso"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["Contoso Studio"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the studio.", model);

        Assert.AreEqual(1, Model(page).Rows.Count);
    });
}
