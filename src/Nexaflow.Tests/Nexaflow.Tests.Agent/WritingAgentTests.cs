using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

using NSubstitute;

using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.Tests.Runtimes;
using Nexaflow.Session.Services;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Writing page, over a Markdown document (counted in lines) and a rich-text one (counted in paragraphs): what the
/// model is told of each, that each tool does what it says to the document on the page — and to the file only once saved, with the
/// user's approval — and that editing, saving and switching the view leave the page as the toolbar does.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("writing-ai-act")]
public class WritingAgentTests
{
    private static readonly string Markdown = PageSamples.Writing().Params["path"];

    private static WritingViewModel ModelOf(OpenedPage page) => (WritingViewModel)page.ViewModel;

    private static string[] LinesOfMarkdown() => File.ReadAllLines(Markdown);

    private static string Source(OpenedPage page) => ModelOf(page).Source.Replace("\r\n", "\n");

    private static void OnMarkdownCopy(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Writing().OnACopy(), body);

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Writing")]
    [CoversNode("writing-ai-context")]
    public void TheModelIsToldTheDocument_ItsShape_AndWhatIsOnScreen() => UiTurns.OnUi(async () =>
    {
        using var markdown = await OpenedPage.OpenAsync(PageSamples.Writing());

        var asked = await markdown.AskAsync("What is this?", ModelPlays.Answering("A document."));

        var told = asked.Instructions();
        StringAssert.Contains(told, markdown.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'mermaid-journey.md'");
        StringAssert.Contains(told, "read-only until editing starts");
        StringAssert.Contains(told, "Showing the rendered (inline-edit) view.");
        StringAssert.Contains(told, "Outline:");
        StringAssert.Contains(told, "My working day");
        StringAssert.Contains(told, "On screen, lines 1–");
        StringAssert.Contains(told, "1: " + LinesOfMarkdown()[0]);

        using var rich = await OpenedPage.OpenAsync(PageSamples.RichText());

        var paragraphs = (await rich.AskAsync("What is this?", ModelPlays.Answering("A report."))).Instructions();

        StringAssert.Contains(paragraphs, "'sample.rtf'");
        StringAssert.Contains(paragraphs, "paragraph(s)");
        StringAssert.Contains(paragraphs, "1: Quarterly report");
        StringAssert.Contains(paragraphs, "read_paragraphs");
    });

    [TestMethod]
    [CoversNode("writing-ai-context")]
    public void ThePageBecomesReady_OverADocumentThatCannotBeRead() => UiTurns.OnUi(async () =>
    {
        var folder = TestTemp.CreateSubdirectory("writing-unread-").FullName;
        static PageSample Over(string path) => new("Writing", new Dictionary<string, string> { ["path"] = path });

        using (var gone = await OpenedPage.OpenAsync(Over(Path.Combine(folder, "gone.md"))))
            StringAssert.Contains(gone.Context, "gone.md", "a document that is not there still says which it is");

        var locked = Path.Combine(folder, "locked.md");
        File.WriteAllText(locked, "# Locked away");
        using var held = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);
        using var page = await OpenedPage.OpenAsync(Over(locked));

        StringAssert.Contains(page.Context, "locked.md");
        Assert.IsFalse(page.Context.Contains("Locked away"), "what another program holds is not read");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Writing/read_document")]
    [CoversNode("markdown-ai-act-read-document")]
    public void ReadDocument_GivesTheModelTheWholeSource() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        var run = await page.CalledAsync("read_document");

        run.AssertCalledOnce("read_document");
        var lines = LinesOfMarkdown();
        StringAssert.Contains(run.AnswerToStep(0), lines[0]);
        StringAssert.Contains(run.AnswerToStep(0), lines.Last(line => line.Length > 0), "to its last line");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/read_lines")]
    [CoversNode("writing-ai-read-units")]
    public void ReadLines_GivesTheModelThoseLines_NumberedAsTheFiles() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        var lines = LinesOfMarkdown();

        var run = await page.CalledAsync("read_lines", new JsonObject { ["start_line"] = 3, ["count"] = 2 });

        run.AssertCalledOnce("read_lines");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "3: " + lines[2]);
        StringAssert.Contains(answer, "4: " + lines[3]);
        Assert.IsFalse(answer.Contains("5: " + lines[4]), "as many as were asked for");
        StringAssert.Contains(answer, "continue at start_line 5");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/read_paragraphs")]
    [CoversNode("writing-ai-read-units")]
    public void ReadParagraphs_GivesTheModelTheWordsARichDocumentDraws() => AgentTest.OnUi(PageSamples.RichText(), async page =>
    {
        var run = await page.CalledAsync("read_paragraphs", new JsonObject { ["start_paragraph"] = 1, ["count"] = 2 });

        run.AssertCalledOnce("read_paragraphs");
        StringAssert.Contains(run.AnswerToStep(0), "1: Quarterly report");
        StringAssert.Contains(run.AnswerToStep(0), "2: The importer was fixed in alpha42.");
        Assert.IsFalse(run.AnswerToStep(0).Contains("\\par"), "not the markup it is written in");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/find_text")]
    [CoversNode("writing-ai-find-text")]
    public void FindText_TellsTheModelTheLines_AndShowsTheReaderTheSameSearch() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        var run = await page.CalledAsync("find_text", new JsonObject { ["query"] = "journey" });

        run.AssertCalledOnce("find_text");
        var expected = Regex.Matches(File.ReadAllText(Markdown), "journey", RegexOptions.IgnoreCase).Count;
        StringAssert.Contains(run.AnswerToStep(0), $"{expected} match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "line 1: " + LinesOfMarkdown()[0]);
        Assert.IsTrue(ModelOf(page).IsSearchActive, "the page shows the search");
        Assert.IsTrue(ModelOf(page).SearchMatchCount > 0, "with its matches marked");

        var none = await page.CalledAsync("find_text", new JsonObject { ["query"] = "JOURNEY", ["case_sensitive"] = true });

        StringAssert.Contains(none.AnswerToStep(0), "Nothing matched.");
        Assert.AreEqual(0, ModelOf(page).SearchMatchCount);
    });

    [TestMethod]
    [AgentCovers("tool:Writing/copy_visible_text")]
    [CoversNode("writing-ai-copy-visible-text")]
    public void CopyVisibleText_PutsTheWordsOnScreenOnTheClipboard() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        string? placed = null;
        page.Runtime.ShellServices.Clipboard.WriteAsync(Arg.Any<IDragPayload>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                placed = call.Arg<IDragPayload>().Text();
                return Task.FromResult(true);
            });

        var run = await page.CalledAsync("copy_visible_text");

        run.AssertCalledOnce("copy_visible_text");
        StringAssert.Contains(run.AnswerToStep(0), "Copied");
        Assert.IsNotNull(placed, "something was put on the clipboard");
        StringAssert.StartsWith(placed, LinesOfMarkdown()[0]);
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Writing/search_page")]
    [CoversNode("writing-ai-act")]
    public void SearchPage_GivesTheModelTheMatches_AndLeavesWhatTheReaderSeesAlone() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "working day" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "## My working day");
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/show_search_results")]
    [CoversNode("writing-ai-act")]
    public void ShowSearchResults_TellsTheModelADocumentCannotBeNarrowed() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"journey"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["0"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me where journeys come up.", model);

        Assert.AreEqual(3, run.Steps);
        StringAssert.Contains(run.AnswerToStep(1), "This page cannot display an arbitrary subset of matches.");
    });

    // ── Changing the document ─────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Writing/edit_lines")]
    [CoversNode("writing-ai-edit-units")]
    public void EditLines_WritesInTheDocumentOnThePage_OnceTheUserAllows_AndLeavesTheFileAlone() => OnMarkdownCopy(async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllText(path);
        var edit = new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "# A day of my own" };

        await page.CalledAsync("edit_lines", edit, approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(ModelOf(page).IsDirty, "a declined edit is not made");

        var run = await page.CalledAsync("edit_lines", (JsonObject)edit.DeepClone());

        run.AssertCalledOnce("edit_lines");
        Assert.AreEqual(1, run.Approver.BatchRequests, "an edit is put to the user first");
        StringAssert.StartsWith(Source(page), "# A day of my own\n");
        Assert.IsTrue(ModelOf(page).IsDirty);
        Assert.IsTrue(ModelOf(page).IsEditing, "and the page is editing, as it is when the reader writes");
        StringAssert.Contains(page.Context, "unsaved changes");
        Assert.AreEqual(before, File.ReadAllText(path), "the file is the user's to save");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/edit_paragraphs")]
    [CoversNode("writing-ai-edit-units")]
    public void EditParagraphs_WritesTheWordsInARichDocument() => AgentTest.OnUi(PageSamples.RichText().OnACopy(), async page =>
    {
        var run = await page.CalledAsync("edit_paragraphs", new JsonObject
        {
            ["start_paragraph"] = 2, ["end_paragraph"] = 2, ["new_text"] = "The exporter was fixed too.",
        });

        run.AssertCalledOnce("edit_paragraphs");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(page.Context, "2: The exporter was fixed too.");
        Assert.IsFalse(page.Context.Contains("alpha42"));
    });

    [TestMethod]
    [AgentCovers("tool:Writing/replace_in_range")]
    [CoversNode("writing-ai-replace-in-range")]
    public void ReplaceInRange_ReplacesOnThoseLinesOnly_KeepingTheSpacesAsWritten() => OnMarkdownCopy(async page =>
    {
        var lines = LinesOfMarkdown();

        var run = await page.CalledAsync("replace_in_range", new JsonObject
        {
            ["start_line"] = 1, ["end_line"] = 1, ["find"] = " User journey", ["replace"] = " Reader journey ",
        });

        run.AssertCalledOnce("replace_in_range");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), "Replaced 1 occurrence(s)");
        Assert.AreEqual(lines[0].Replace(" User journey", " Reader journey "), Source(page).Split('\n')[0]);
        Assert.AreEqual(lines[2], Source(page).Split('\n')[2], "no line outside the range");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/replace_all")]
    [CoversNode("markdown-ai-act-replace-all")]
    public void ReplaceAll_ReplacesThroughTheWholeDocument_AndSaysHowMany() => OnMarkdownCopy(async page =>
    {
        var occurrences = Regex.Matches(File.ReadAllText(Markdown), "journey", RegexOptions.IgnoreCase).Count;

        var run = await page.CalledAsync("replace_all", new JsonObject { ["find"] = "journey", ["replace"] = "voyage" });

        run.AssertCalledOnce("replace_all");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), $"Replaced {occurrences} occurrence(s)");
        Assert.IsFalse(Source(page).Contains("journey", StringComparison.OrdinalIgnoreCase));
    });

    [TestMethod]
    [AgentCovers("tool:Writing/set_document")]
    [CoversNode("markdown-ai-act-set-document")]
    public void SetDocument_ReplacesTheWholeSource_OnceTheUserAllows() => OnMarkdownCopy(async page =>
    {
        var document = new JsonObject { ["text"] = "# New\n\nAll of it.\n" };

        await page.CalledAsync("set_document", document, approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(ModelOf(page).IsDirty);

        var run = await page.CalledAsync("set_document", (JsonObject)document.DeepClone());

        run.AssertCalledOnce("set_document");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual("# New\n\nAll of it.\n", Source(page));
        StringAssert.Contains(page.Context, "3: All of it.");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/save_file")]
    [CoversNode("markdown-ai-act-save-file")]
    public void SaveFile_WritesTheFileOnceTheUserAllows_AndSaysWhenItCouldNot() => OnMarkdownCopy(async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllText(path);

        var clean = await page.CalledAsync("save_file");
        StringAssert.Contains(clean.AnswerToStep(0), "no unsaved edits");

        await page.CalledAsync("edit_lines", new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "# FIRST" });
        await page.CalledAsync("save_file", approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, File.ReadAllText(path), "a declined save writes nothing");

        var saved = await page.CalledAsync("save_file");

        saved.AssertCalledOnce("save_file");
        Assert.AreEqual(1, saved.Approver.BatchRequests);
        StringAssert.Contains(saved.AnswerToStep(0), "Saved the file");
        Assert.IsFalse(ModelOf(page).IsDirty);
        StringAssert.StartsWith(File.ReadAllText(path), "# FIRST");

        await page.CalledAsync("edit_lines", new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "# AGAIN" });
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var refused = await page.CalledAsync("save_file");

            StringAssert.Contains(refused.AnswerToStep(0), "did not complete", "a save that failed is never told as done");
            Assert.IsTrue(ModelOf(page).IsDirty);
            StringAssert.StartsWith(File.ReadAllText(path), "# FIRST");
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    });

    [TestMethod]
    [AgentCovers("tool:Writing/set_view_mode")]
    [CoversNode("markdown-ai-act-set-view-mode")]
    public void SetViewMode_SwitchesWhatThePageShows() => AgentTest.OnUi(PageSamples.Writing(), async page =>
    {
        var split = await page.CalledAsync("set_view_mode", new JsonObject { ["mode"] = "split" });

        split.AssertCalledOnce("set_view_mode");
        Assert.AreEqual(WritingViewMode.Split, ModelOf(page).ViewMode);
        StringAssert.Contains(page.Context, "split (raw source beside rendered inline-edit)");

        await page.CalledAsync("set_view_mode", new JsonObject { ["mode"] = "rendered" });
        Assert.AreEqual(WritingViewMode.Rendered, ModelOf(page).ViewMode);
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Writing/Writing_ViewMode")]
    [AgentCovers("action:Writing/Writing_Edit")]
    [AgentCovers("action:Writing/Writing_Save")]
    [CoversNode("markdown-ai-act-set-view-mode")]
    [CoversNode("writing-ai-edit-units")]
    [CoversNode("markdown-ai-act-save-file")]
    public void SwitchingEditingAndSaving_LeaveThePageAndFileAsTheToolbarDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Writing().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Writing().OnACopy());

        // By hand: the view slider to the raw source, the Edit button, a letter typed at the very start, the Save button.
        byHand.Named<Slider>("Writing_ViewMode").Value = (int)WritingViewMode.Source;
        byHand.Settle();
        byHand.Press("Writing_Edit");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsEditing, "editing starts");

        var box = byHand.Named<Control>("Writing_SourceBox");
        var window = (Window)TopLevel.GetTopLevel(byHand.View)!;
        box.Focus();
        byHand.Settle();
        window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.Control);
        window.KeyTextInput("X");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsDirty, "the letter is written");
        byHand.Press("Writing_Save");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsDirty, "the file is saved");

        await byAgent.CalledAsync("set_view_mode", new JsonObject { ["mode"] = "source" });
        await byAgent.CalledAsync("edit_lines", new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "X" + LinesOfMarkdown()[0] });
        await byAgent.CalledAsync("save_file");

        CollectionAssert.AreEqual(File.ReadAllBytes(ModelOf(byHand).FilePath), File.ReadAllBytes(ModelOf(byAgent).FilePath),
                                  "the two leave the same file");
        Assert.AreEqual(ModelOf(byHand).ViewMode, ModelOf(byAgent).ViewMode);
        Assert.AreEqual(ModelOf(byHand).IsEditing, ModelOf(byAgent).IsEditing);
    });

    // ── The outline, the file changed on disk, and saving as another ─────────

    [TestMethod]
    [AgentCovers("tool:Writing/show_outline")]
    [AgentCovers("action:Writing/Writing_ToggleOutline")]
    [CoversNode("writing-ai-act-show-outline")]
    public void ShowOutline_LeavesThePageAsTheOutlineButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Writing());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Writing());

        byHand.Press("Writing_ToggleOutline");
        var opened = await byAgent.CalledAsync("show_outline", new JsonObject { ["show"] = true });

        opened.AssertCalledOnce("show_outline");
        Assert.IsTrue(ModelOf(byAgent).ShowOutline);
        Assert.AreEqual(ModelOf(byHand).ShowOutline, ModelOf(byAgent).ShowOutline);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Press("Writing_ToggleOutline");
        await byAgent.CalledAsync("show_outline", new JsonObject { ["show"] = false });

        Assert.IsFalse(ModelOf(byAgent).ShowOutline);
        Assert.AreEqual(ModelOf(byHand).ShowOutline, ModelOf(byAgent).ShowOutline);

        await byAgent.CalledAsync("set_view_mode", new JsonObject { ["mode"] = "source" });
        var source = await byAgent.CalledAsync("show_outline", new JsonObject { ["show"] = true });
        StringAssert.Contains(source.AnswerToStep(0), "rendered or split view");
    });

    [TestMethod]
    [AgentCovers("tool:Writing/reload_from_disk")]
    [AgentCovers("action:Writing/Writing_Reload")]
    [CoversNode("writing-ai-act-reload-from-disk")]
    public void ReloadFromDisk_PutsTheFileAsItIsOnDiskInThePage_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (handRuntime, handWindow) = AgentTest.Windowed();
        var (agentRuntime, _) = AgentTest.Windowed();
        handWindow.Answers = true;
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Writing().OnACopy(), handRuntime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Writing().OnACopy(), agentRuntime);
        var edit = new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "# A day of my own" };
        await byHand.CalledAsync("edit_lines", (JsonObject)edit.DeepClone());
        await byAgent.CalledAsync("edit_lines", (JsonObject)edit.DeepClone());
        Assert.IsTrue(ModelOf(byAgent).IsDirty);

        byHand.Press("Writing_Reload");
        await ModelOf(byHand).Settled;
        await byAgent.CalledAsync("reload_from_disk", approver: new RecordingApprover { BatchResult = false });
        Assert.IsTrue(ModelOf(byAgent).IsDirty, "a declined reload drops nothing");

        var run = await byAgent.CalledAsync("reload_from_disk");

        run.AssertCalledOnce("reload_from_disk");
        Assert.AreEqual(1, run.Approver.BatchRequests, "dropping edits is put to the user first");
        Assert.IsFalse(ModelOf(byAgent).IsDirty);
        Assert.AreEqual(ModelOf(byHand).IsDirty, ModelOf(byAgent).IsDirty);
        Assert.AreEqual(Source(byHand), Source(byAgent));
        Assert.AreEqual(File.ReadAllText(ModelOf(byAgent).FilePath).Replace("\r\n", "\n"), Source(byAgent));
    });

    [TestMethod]
    [AgentCovers("tool:Writing/save_as")]
    [AgentCovers("action:Writing/Writing_SaveAs")]
    [CoversNode("writing-ai-act-save-as")]
    public void SaveAs_WritesTheDocumentAsAnotherFile_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var pickers = Substitute.For<Nexaflow.Session.Services.IFilePickers>();
        pickers.PickSaveFileAsync(default, default!, default!, default!, default, default, default)
               .ReturnsForAnyArgs(call => Task.FromResult<string?>(Path.Combine((string)call[4]!, "by-hand.md")));
        var (handRuntime, _)  = AgentTest.Windowed(pickers: pickers);
        var (agentRuntime, _) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Writing().OnACopy(), handRuntime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Writing().OnACopy(), agentRuntime);
        var target = Path.Combine(Path.GetDirectoryName(ModelOf(byAgent).FilePath)!, "by-agent.md");
        var write = new JsonObject { ["path"] = target };

        await byAgent.CalledAsync("save_as", (JsonObject)write.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(File.Exists(target), "a declined save writes nothing");

        byHand.Press("Writing_SaveAs");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).FileName == "by-hand.md", "the page follows the file");
        var run = await byAgent.CalledAsync("save_as", write);

        run.AssertCalledOnce("save_as");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual("by-agent.md", ModelOf(byAgent).FileName, "the page follows the file");
        Assert.AreEqual(File.ReadAllText(ModelOf(byHand).FilePath), File.ReadAllText(target), "the two write the same document");

        var elsewhere = await byAgent.CalledAsync("save_as", new JsonObject { ["path"] = Path.Combine(Path.GetDirectoryName(target)!, "notes.exe") });
        StringAssert.Contains(elsewhere.AnswerToStep(0), "is saved as");
        var relative = await byAgent.CalledAsync("save_as", new JsonObject { ["path"] = "notes.md" });
        StringAssert.Contains(relative.AnswerToStep(0), "full path");
    });

    /// <summary>A document of its own in a folder of its own, and a Writing page over it on a runtime whose Documents model is the scripted reader.</summary>
    private static async Task<(OpenedPage Page, string Folder, FakeWindowHost Window)> OnADocumentAsync()
    {
        var folder = TestTemp.CreateSubdirectory("agent-writing-doc-").FullName;
        var file   = Path.Combine(folder, "pets.md");
        File.WriteAllText(file, "# Pets\n\nCats purr.\n\nDogs bark.\n");
        var (runtime, window) = AgentTest.Windowed(null, new BackgroundActivityManager(TestRuntimes.CurrentUi()));
        var reader = ShellToolsAgentTests.Reader();
        AgentServices.Configured(runtime.AiService, ModelPlays.Answering("Done."), [(Nexaflow.Features.Common.AiAbility.Documents, reader)]);
        var page = await OpenedPage.OpenAsync(new PageSample("Writing", new Dictionary<string, string> { ["path"] = file }), runtime);
        window.AddTab(page.Page);
        window.ActiveTab = page.Page;
        page.Rows[Nexaflow.Features.Common.AiAbility.Documents] = reader;
        return (page, folder, window);
    }

    /// <summary>What the one new file in a folder holds, with where it was made and the document's name left out, for comparing two made in two places.</summary>
    private static async Task<string> MadeAsync(OpenedPage page, FakeWindowHost window, string folder)
    {
        await page.SettleUntilAsync(() => window.Tabs.Count == 2, "the new document opens beside the one it was made from");
        var made = (WritingViewModel)window.Tabs.Single(tab => tab != page.Page).GetOrCreateViewModel()!;
    await made.Loaded;
        Assert.AreEqual(1, Directory.GetFiles(folder).Length, "it opens unsaved, for the person to save where they choose");
        return made.Source.Replace(Path.GetFileName(folder), "<folder>");
    }

    [TestMethod]
    [AgentCovers("action:Writing/Writing_Summarize")]
    [CoversNode("agent-document-tools")]
    public void Summarize_MakesTheSameSummary_AsTheButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, handFolder, handWindow)   = await OnADocumentAsync();
        var (byAgent, agentFolder, agentWindow) = await OnADocumentAsync();
        using var _ = byHand;
        using var __ = byAgent;

        await ModelOf(byHand).SummarizeCommand.ExecuteAsync(null);
        await byAgent.AskedFirstAsync("summarize_document", new JsonObject { ["document"] = Path.Combine(agentFolder, "pets.md") },
                                      () => agentWindow.Tabs.Count == 1);

        var byButton = await MadeAsync(byHand, handWindow, handFolder);
        var byTool   = await MadeAsync(byAgent, agentWindow, agentFolder);
        Assert.AreEqual(byButton, byTool);
        StringAssert.Contains(byTool, "Cats purr and dogs bark.");
        StringAssert.Contains(File.ReadAllText(Path.Combine(agentFolder, "pets.md")), "Cats purr.", "the document is left as it was");
    });

    [TestMethod]
    [AgentCovers("action:Writing/Writing_Translate")]
    [AgentCovers("action:Writing/Writing_TranslateGo")]
    [AgentCovers("action:Writing/Writing_TranslateTo")]
    [CoversNode("agent-document-tools")]
    public void Translate_MakesTheSameTranslation_AsTheButtonsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, handFolder, handWindow)   = await OnADocumentAsync();
        var (byAgent, agentFolder, agentWindow) = await OnADocumentAsync();
        using var _ = byHand;
        using var __ = byAgent;

        ModelOf(byHand).OpenTranslateCommand.Execute(null);
        ModelOf(byHand).TranslateInto = "fr";
        await ModelOf(byHand).TranslateCommand.ExecuteAsync(null);
        await byAgent.AskedFirstAsync("translate_document",
            new JsonObject { ["document"] = Path.Combine(agentFolder, "pets.md"), ["language"] = "fr" }, () => agentWindow.Tabs.Count == 1);

        var byButtons = await MadeAsync(byHand, handWindow, handFolder);
        var byTool    = await MadeAsync(byAgent, agentWindow, agentFolder);
        Assert.AreEqual(byButtons, byTool);
        StringAssert.Contains(byTool, "DOGS BARK.");
    });
}
