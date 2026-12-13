using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Compressed.ViewModels;
using Nexaflow.Localization;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the archive page, on <c>archive/sample.zip</c> of the shared samples: what the model is told of the archive, that it
/// reads and checks it without extracting anything, and that what it searches for is shown to the user only when it says so.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("compressed-ai-act")]
public class CompressedAgentTests
{
    private static CompressedViewModel ModelOf(OpenedPage page) => (CompressedViewModel)page.ViewModel;

    private static string TextOfEntry(string name)
    {
        using var zip = ZipFile.OpenRead(PageSamples.Compressed().Params["path"]);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    [TestMethod]
    [AgentCovers("context:Compressed")]
    [CoversNode("compressed-ai-context")]
    public void TheModelIsToldTheArchiveAndItsTopLevel() => AgentTest.OnUi(PageSamples.Compressed(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("An archive."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'sample.zip'");
        StringAssert.Contains(told, "readme.txt");
        StringAssert.Contains(told, ModelOf(page).EntryCountText);
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/list_entries")]
    [CoversNode("compressed-ai-act-list-entries")]
    public void ListEntries_GivesTheWholeManifest_OrTheFolderAskedFor() => AgentTest.OnUi(PageSamples.Compressed(), async page =>
    {
        var run = await page.CalledAsync("list_entries");

        run.AssertCalledOnce("list_entries");
        StringAssert.Contains(run.AnswerToStep(0), "2 file(s)");
        StringAssert.Contains(run.AnswerToStep(0), "readme.txt");
        StringAssert.Contains(run.AnswerToStep(0), "docs/data.json");

        var under = await page.CalledAsync("list_entries", new JsonObject { ["prefix"] = "docs/" });

        StringAssert.Contains(under.AnswerToStep(0), "docs/data.json");
        Assert.IsFalse(under.AnswerToStep(0).Contains("readme.txt"), "only what is under the folder asked for");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/read_entry")]
    [CoversNode("compressed-ai-act-read-entry")]
    public void ReadEntry_GivesTheModelAnEntrysText_AndSaysWhenThereIsNone() => AgentTest.OnUi(PageSamples.Compressed(), async page =>
    {
        var run = await page.CalledAsync("read_entry", new JsonObject { ["path"] = "docs/data.json" });

        run.AssertCalledOnce("read_entry");
        StringAssert.Contains(run.AnswerToStep(0), TextOfEntry("docs/data.json").TrimEnd());
        StringAssert.Contains((await page.CalledAsync("read_entry", new JsonObject { ["path"] = "nope.txt" })).AnswerToStep(0),
                              "No file entry 'nope.txt'");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/test_archive")]
    [AgentCovers("action:Compressed/Compressed_Test")]
    [CoversNode("compressed-ai-act-test-archive")]
    public void TestArchive_ReadsEveryEntryBack_AsTheTestButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Compressed());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Compressed());

        byHand.Press("Compressed_Test");
        var passed = Str.Format("Compressed.Status.TestPassedFormat", 2);
        await byHand.SettleUntilAsync(() => ModelOf(byHand).StatusText == passed, "the button reads both entries");

        var run = await byAgent.CalledAsync("test_archive");

        run.AssertCalledOnce("test_archive");
        StringAssert.Contains(run.AnswerToStep(0), "all 2 entries read back cleanly");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/search_page")]
    public void SearchPage_GivesTheModelTheEntries_AndLeavesWhatTheUserSeesAlone() => AgentTest.OnUi(PageSamples.Compressed(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "data" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "data.json");
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/show_search_results")]
    public void ShowSearchResults_ShowsTheUserTheEntriesTheModelKept() => AgentTest.OnUi(PageSamples.Compressed(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"data"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the data.", model);

        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.IsTrue(ModelOf(page).IsSearchActive);
        Assert.AreEqual(1, ModelOf(page).SearchMatchCount);
    });
}
