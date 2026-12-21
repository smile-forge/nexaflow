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

    // ── Acting on the image, as its buttons do ──────────────────────────────────

    private static void OnTwoCopies(Func<OpenedPage, DoubledShell, OpenedPage, DoubledShell, Task> body) => UiTurns.OnUi(async () =>
    {
        var handShell = new DoubledShell();
        var toolShell = new DoubledShell();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.VirtualDiskOnACopy(handShell));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.VirtualDiskOnACopy(toolShell));
        await body(byHand, handShell, byTool, toolShell);
    });

    private static string[] FilesUnder(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                     .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    private static string Asked(Nexaflow.Elevation.Contracts.ElevatedRequest request) =>
        string.Join(";", request.Operations.Select(op => op.Op + " " + string.Join(",", op.Args.Where(a => a.Key != Nexaflow.Elevation.Contracts.ElevatedArgs.ImagePath).OrderBy(a => a.Key).Select(a => $"{a.Key}={a.Value}"))));

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/extract_disk_image")]
    [AgentCovers("action:VirtualDisk/VirtualDisk_Extract")]
    [CoversNode("virtual-disk-viewer-ai-act-extract-disk-image")]
    public void ExtractDiskImage_AsksFirst_AndWritesWhatTheExtractButtonWrites() => OnTwoCopies(async (byHand, handShell, byTool, _) =>
    {
        var handFolder = TestTemp.CreateSubdirectory("agent-disk-out-").FullName;
        var toolFolder = Path.Combine(TestTemp.CreateSubdirectory("agent-disk-out-").FullName, "out");
        handShell.PicksFolder = handFolder;

        byHand.Press("VirtualDisk_Extract");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).StatusText.Contains(handFolder), "the button extracts into the folder picked");

        var answer = await byTool.AskedFirstAsync("extract_disk_image", new JsonObject { ["destination"] = toolFolder },
                                                  () => !Directory.Exists(toolFolder));

        StringAssert.Contains(answer, toolFolder);
        Assert.IsTrue(FilesUnder(handFolder).Contains("README.TXT"));
        CollectionAssert.AreEqual(FilesUnder(handFolder), FilesUnder(toolFolder));
    });

    [TestMethod]
    [AgentCovers("tool:VirtualDisk/mount_disk_image")]
    [AgentCovers("action:VirtualDisk/VirtualDisk_Mount")]
    [CoversNode("virtual-disk-viewer-ai-act-mount-disk-image")]
    public void MountDiskImage_AsksFirst_AndMakesTheElevatedRunTheMountButtonMakes() => OnTwoCopies(async (byHand, handShell, byTool, toolShell) =>
    {
        static Nexaflow.Elevation.Contracts.ElevatedResult Mounted(Nexaflow.Elevation.Contracts.ElevatedRequest request)
        {
            var done = Nexaflow.Elevation.Contracts.ElevatedOperationResult.Ok(Nexaflow.Elevation.Contracts.ElevatedOps.DiskMount, "mounted");
            done.Data[Nexaflow.Elevation.Contracts.ElevatedArgs.DriveLetter] = "Z:";
            return Nexaflow.Elevation.Contracts.ElevatedResult.FromOperations([done]);
        }
        handShell.Elevates = Mounted;
        toolShell.Elevates = Mounted;

        byHand.Press("VirtualDisk_Mount");
        await byHand.SettleUntilAsync(() => handShell.Elevations.Count == 1, "the button asks for the mount to be elevated");

        var answer = await byTool.AskedFirstAsync("mount_disk_image", null, () => toolShell.Elevations.Count == 0);

        StringAssert.Contains(answer, "Mounted as Z:");
        Assert.AreEqual(Asked(handShell.Elevations.Single()), Asked(toolShell.Elevations.Single()));
        Assert.AreEqual(1, toolShell.Elevations.Count, "the declined call elevated nothing");
    });
}
