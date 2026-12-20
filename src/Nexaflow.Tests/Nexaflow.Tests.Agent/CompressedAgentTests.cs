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

    // ── Acting on the archive, as the action bar does ───────────────────────────

    /// <summary>The page over its own copy of the archive, a test's shell answering its pickers, and one more opened over another
    /// copy: what is done by hand to one and by tool to the other can then be held side by side.</summary>
    private static void OnTwoCopies(Func<OpenedPage, DoubledShell, OpenedPage, DoubledShell, Task> body) => UiTurns.OnUi(async () =>
    {
        var handShell = new DoubledShell();
        var toolShell = new DoubledShell();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.CompressedOnACopy(handShell));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.CompressedOnACopy(toolShell));
        await body(byHand, handShell, byTool, toolShell);
    });

    private static string[] FilesUnder(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                     .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal)];

    private static string ArchiveFolder(OpenedPage page) => Path.GetDirectoryName(ModelOf(page).ArchivePath)!;

    private static string[] FilesBesideTheArchive(OpenedPage page) =>
        [.. Directory.EnumerateFiles(ArchiveFolder(page)).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    private static string EntriesOf(OpenedPage page) =>
        string.Join("|", ModelOf(page).Pane.Listing.Entries.Select(row => row.Name).Order(StringComparer.Ordinal));

    [TestMethod]
    [AgentCovers("tool:Compressed/extract_archive")]
    [AgentCovers("action:Compressed/Compressed_Extract")]
    [CoversNode("compressed-ai-act-extract-archive")]
    public void ExtractArchive_AsksFirst_AndWritesWhatTheExtractButtonWrites() => OnTwoCopies(async (byHand, handShell, byTool, _) =>
    {
        var handFolder = TestTemp.CreateSubdirectory("agent-extract-").FullName;
        var toolFolder = Path.Combine(TestTemp.CreateSubdirectory("agent-extract-").FullName, "out");
        handShell.PicksFolder = handFolder;

        byHand.Press("Compressed_Extract");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).StatusText.Contains(handFolder), "the button extracts into the folder picked");

        var answer = await byTool.AskedFirstAsync("extract_archive", new JsonObject { ["destination"] = toolFolder },
                                                  () => !Directory.Exists(toolFolder));

        StringAssert.Contains(answer, toolFolder);
        CollectionAssert.AreEqual(FilesUnder(handFolder), FilesUnder(toolFolder), "the same entries, in the same folders");
        Assert.AreEqual(ModelOf(byHand).StatusText.Replace(handFolder, "·"), ModelOf(byTool).StatusText.Replace(toolFolder, "·"));
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/extract_archive")]
    [CoversNode("compressed-ai-act-extract-archive")]
    public void ExtractArchive_RefusesAFolderThatIsNotAFullPath() => AgentTest.OnUi(PageSamples.Compressed(), async page =>
    {
        var run = await page.CalledAsync("extract_archive", new JsonObject { ["destination"] = "out" });

        StringAssert.Contains(run.AnswerToStep(0), "is not a full path");
        Assert.IsFalse(Directory.Exists("out"));
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/add_to_archive")]
    [AgentCovers("action:Compressed/Compressed_AddFile")]
    [CoversNode("compressed-ai-act-add-to-archive")]
    public void AddToArchive_AsksFirst_AndAddsWhatTheAddFileButtonAdds() => OnTwoCopies(async (byHand, handShell, byTool, _) =>
    {
        var extra = Path.Combine(TestTemp.CreateSubdirectory("agent-add-").FullName, "notes.txt");
        File.WriteAllText(extra, "added");
        handShell.PicksFile = extra;

        byHand.Press("Compressed_AddFile");
        await byHand.SettleUntilAsync(() => EntriesOf(byHand).Contains("notes.txt"), "the button adds the file picked");

        var answer = await byTool.AskedFirstAsync("add_to_archive", new JsonObject { ["path"] = extra },
                                                  () => !EntriesOf(byTool).Contains("notes.txt"));

        StringAssert.Contains(answer, "Added 1 file");
        Assert.AreEqual(EntriesOf(byHand), EntriesOf(byTool));
        Assert.AreEqual(ModelOf(byHand).EntryCountText, ModelOf(byTool).EntryCountText);
        Assert.AreEqual(ModelOf(byHand).StatusText, ModelOf(byTool).StatusText);

        var missing = await byTool.CalledAsync("add_to_archive", new JsonObject { ["path"] = Path.Combine(Path.GetDirectoryName(extra)!, "vanished.txt") });
        StringAssert.Contains(missing.AnswerToStep(0), "Nothing was added");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/convert_archive")]
    [AgentCovers("action:Compressed/Compressed_Convert")]
    [AgentCovers("action:Compressed/Compressed_ConvertOption")]
    [CoversNode("compressed-ai-act-convert-archive")]
    public void ConvertArchive_AsksFirst_AndWritesWhatTheFormatPickWrites() => OnTwoCopies(async (byHand, _, byTool, _) =>
    {
        var format = ModelOf(byHand).ConvertFormats.First(f => f.StartsWith("tar", StringComparison.Ordinal));
        var before = FilesBesideTheArchive(byTool);

        byHand.Press("Compressed_Convert");
        byHand.PressOnRow("Compressed_ConvertOption", row => row is ChoiceOption option && option.Value == format);
        await byHand.SettleUntilAsync(() => FilesBesideTheArchive(byHand).Length > before.Length && !ModelOf(byHand).IsBusy, "the pick writes the copy");

        var answer = await byTool.AskedFirstAsync("convert_archive", new JsonObject { ["format"] = format.ToUpperInvariant() },
                                                  () => FilesBesideTheArchive(byTool).SequenceEqual(before));

        StringAssert.Contains(answer, "sample");
        CollectionAssert.AreEqual(FilesBesideTheArchive(byHand), FilesBesideTheArchive(byTool));
        Assert.AreEqual(ModelOf(byHand).StatusText, ModelOf(byTool).StatusText);

        var unknown = await byTool.CalledAsync("convert_archive", new JsonObject { ["format"] = "rar" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Cannot convert to 'rar'");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/recompress_archive")]
    [AgentCovers("action:Compressed/Compressed_Recompress")]
    [AgentCovers("action:Compressed/Compressed_RecompressOption")]
    [CoversNode("compressed-ai-act-recompress-archive")]
    public void RecompressArchive_AsksFirst_AndRewritesAsTheLevelPickDoes() => OnTwoCopies(async (byHand, _, byTool, _) =>
    {
        var untouched = new FileInfo(ModelOf(byTool).ArchivePath).Length;

        byHand.Press("Compressed_Recompress");
        byHand.PressOnRow("Compressed_RecompressOption", row => row is ChoiceOption option && option.Value == "0");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).StatusText.StartsWith("Recompressed", StringComparison.Ordinal), "the pick rewrites the archive");

        var answer = await byTool.AskedFirstAsync("recompress_archive", new JsonObject { ["level"] = 0 },
                                                  () => new FileInfo(ModelOf(byTool).ArchivePath).Length == untouched);

        StringAssert.Contains(answer, "Recompressed");
        Assert.AreEqual(ModelOf(byHand).StatusText, ModelOf(byTool).StatusText);
        Assert.AreEqual(new FileInfo(ModelOf(byHand).ArchivePath).Length, new FileInfo(ModelOf(byTool).ArchivePath).Length);

        var unknown = await byTool.CalledAsync("recompress_archive", new JsonObject { ["level"] = 4 });
        StringAssert.Contains(unknown.AnswerToStep(0), "'level' is one of 0, 3, 6, 9");
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/sign_archive")]
    [AgentCovers("action:Compressed/Compressed_Sign")]
    [CoversNode("compressed-ai-act-sign-archive")]
    public void SignArchive_AsksFirst_AndSignsAsTheSignButtonDoes() => OnTwoCopies(async (byHand, _, byTool, _) =>
    {
        byHand.Press("Compressed_Sign");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).HasSignature, "the button signs the archive");

        var answer = await byTool.AskedFirstAsync("sign_archive", null, () => !File.Exists(ModelOf(byTool).ArchivePath + ".sig"));

        StringAssert.Contains(answer, "Signed");
        Assert.IsTrue(File.Exists(ModelOf(byTool).ArchivePath + ".sig"));
        Assert.AreEqual(ModelOf(byHand).SignatureText, ModelOf(byTool).SignatureText, "the same person's key signs both");
        Assert.AreEqual(ModelOf(byHand).StatusText, ModelOf(byTool).StatusText);
    });

    [TestMethod]
    [AgentCovers("tool:Compressed/verify_archive_signature")]
    [AgentCovers("action:Compressed/Compressed_Verify")]
    [CoversNode("compressed-ai-act-verify-archive-signature")]
    public void VerifyArchiveSignature_ChecksWithoutAsking_AsTheVerifyButtonDoes() => OnTwoCopies(async (byHand, _, byTool, _) =>
    {
        foreach (var page in new[] { byHand, byTool }) await ModelOf(page).SignArchiveAsync();
        page_Settle(byHand, byTool);

        byHand.Press("Compressed_Verify");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).StatusText == ModelOf(byTool).StatusText || ModelOf(byHand).SignatureText.StartsWith("Verified", StringComparison.Ordinal), "the button checks the signature");

        var run = await byTool.CalledAsync("verify_archive_signature");

        run.AssertCalledOnce("verify_archive_signature");
        Assert.AreEqual(0, run.Approver.BatchRequests, "checking a signature changes nothing, so nobody is asked");
        Assert.AreEqual(ModelOf(byHand).SignatureText, ModelOf(byTool).SignatureText);
        Assert.AreEqual(ModelOf(byHand).StatusText, ModelOf(byTool).StatusText);
    });

    private static void page_Settle(OpenedPage first, OpenedPage second) { first.Settle(); second.Settle(); }
}
