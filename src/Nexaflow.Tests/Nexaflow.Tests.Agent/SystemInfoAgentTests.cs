using System.Text.Json.Nodes;

using Nexaflow.Features.SystemInfo.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the device summary, over a made-up device (<see cref="FakeDeviceSummary"/>): what the model is told of it and what
/// the search of its cards does. Nothing of this computer is probed, and no model is run to check it.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("sysinfo-ai-context-dashboard")]
public class SystemInfoAgentTests
{
    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, body);

    private static string[] Marked(OpenedPage page) =>
        [.. ((SystemInfoViewModel)page.ViewModel).Sections.SelectMany(card => card.Items).Where(fact => fact.IsSearchHit).Select(fact => fact.Label)];

    [TestMethod]
    [AgentCovers("context:SystemInfo")]
    public void TheModelIsToldEveryCard() => OnUi(PageSamples.SystemInfo(), async page =>
    {
        var asked = await page.AskAsync("What is this machine?", ModelPlays.Answering("A workstation."));

        var told = asked.Instructions();
        StringAssert.Contains(told, "Edition: Contoso OS 12");
        StringAssert.Contains(told, "Secure Boot: On");
        StringAssert.Contains(told, "Processor: Fabrikam F9, 16 cores");
    });

    [TestMethod]
    [AgentCovers("context:SystemInfo")]
    public void TheModelIsToldTheSummaryCouldNotBeRead() => OnUi(PageSamples.SystemInfo(new FakeDeviceSummary { Fails = true }), page =>
    {
        StringAssert.Contains(page.Context, "could not be read");
        Assert.IsFalse(page.Context.Contains("still gathering"), "a failed read is not one still under way");
        return Task.CompletedTask;
    });

    [TestMethod]
    [AgentCovers("tool:SystemInfo/search_page")]
    [CoversNode("sysinfo-search")]
    public void SearchPage_FindsFactsByLabelOrValue_AndMarksNothing() => OnUi(PageSamples.SystemInfo(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Fabrikam" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "id=Hardware/Processor");
        Assert.AreEqual(0, Marked(page).Length, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:SystemInfo/show_search_results")]
    [CoversNode("sysinfo-search")]
    public void ShowSearchResults_MarksTheFactsChosen() => OnUi(PageSamples.SystemInfo(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"*o*"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["Hardware/Memory"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Point at the memory.", model);

        CollectionAssert.AreEqual(new[] { "Memory" }, Marked(page));
    });

    [TestMethod]
    [AgentCovers("tool:SystemInfo/refresh_system_information")]
    [AgentCovers("action:SystemInfo/SysInfo_Refresh")]
    [CoversNode("sysinfo-ai-act-refresh-system-information")]
    public void RefreshSystemInformation_GathersAgain_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var handDevice = new FakeDeviceSummary();
        var toolDevice = new FakeDeviceSummary();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.SystemInfo(handDevice));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.SystemInfo(toolDevice));
        handDevice.Edition = "Contoso OS 13";
        toolDevice.Edition = "Contoso OS 13";
        StringAssert.Contains(byTool.Context, "Contoso OS 12", "the page still shows what it gathered before the change");

        byHand.Press("SysInfo_Refresh");
        await byHand.SettleUntilAsync(() => byHand.Context.Contains("Contoso OS 13"), "the button gathers the summary again");

        var run = await byTool.CalledAsync("refresh_system_information");

        run.AssertCalledOnce("refresh_system_information");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(byHand.Context, byTool.Context);
    });
}
