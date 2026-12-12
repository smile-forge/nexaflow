using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.VirtualDisk.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the disk image page, on <c>disk-formats/floppy.vhd</c> of the shared samples, which is read and never mounted: what the
/// model is told of the image, and that it browses and reads inside it without extracting anything.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("virtual-disk-viewer-ai-act")]
public class VirtualDiskAgentTests
{
    private static VirtualDiskViewModel ModelOf(OpenedPage page) => (VirtualDiskViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:VirtualDisk")]
    [CoversNode("virtual-disk-viewer-ai-context")]
    public void TheModelIsToldTheImageItsSchemeAndItsVolumes() => AgentTest.OnUi(PageSamples.VirtualDisk(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A floppy."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'floppy.vhd' (");
        StringAssert.Contains(told, "1 volume, capacity");
    });

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/list_volumes")]
    [CoversNode("virtual-disk-viewer-ai-act-list-volumes")]
    public void ListVolumes_GivesTheVolumeTableThePageShows() => AgentTest.OnUi(PageSamples.VirtualDisk(), async page =>
    {
        var run = await page.CalledAsync("list_volumes");

        run.AssertCalledOnce("list_volumes");
        StringAssert.Contains(run.AnswerToStep(0), "1 volume,");
        StringAssert.Contains(run.AnswerToStep(0), "Volume 1 ");
        StringAssert.Contains(run.AnswerToStep(0), "FAT");
        Assert.AreEqual(1, ModelOf(page).Volumes.Count);
    });

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/list_files")]
    [CoversNode("virtual-disk-viewer-ai-act-list-files")]
    public void ListFiles_ListsInsideTheImage_AndSaysWhenThereIsNoSuchFolder() => AgentTest.OnUi(PageSamples.VirtualDisk(), async page =>
    {
        var run = await page.CalledAsync("list_files");

        run.AssertCalledOnce("list_files");
        StringAssert.Contains(run.AnswerToStep(0), "README.TXT");
        StringAssert.Contains((await page.CalledAsync("list_files", new JsonObject { ["path"] = "nowhere" })).AnswerToStep(0),
                              "No folder 'nowhere' in the disk.");
    });

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/read_file")]
    [CoversNode("virtual-disk-viewer-ai-act-read-file")]
    public void ReadFile_GivesTheModelAFilesTextFromInsideTheImage() => AgentTest.OnUi(PageSamples.VirtualDisk(), async page =>
    {
        var run = await page.CalledAsync("read_file", new JsonObject { ["path"] = "README.TXT" });

        run.AssertCalledOnce("read_file");
        StringAssert.Contains(run.AnswerToStep(0), DiskImageSamples.Readme.TrimEnd());
        StringAssert.Contains((await page.CalledAsync("read_file", new JsonObject { ["path"] = "absent.txt" })).AnswerToStep(0),
                              "No file 'absent.txt' in the disk.");
    });

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/search_page")]
    public void SearchPage_FindsAFileInsideTheImage() => AgentTest.OnUi(PageSamples.VirtualDisk(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "README" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "README.TXT");
    });

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/show_search_results")]
    public void ShowSearchResults_ShowsTheUserWhatTheModelKept() => AgentTest.OnUi(PageSamples.VirtualDisk(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"README"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the readme.", model);

        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
    });
}
