using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Avalonia.Controls;
using Avalonia.Input;

using NSubstitute;

using Nexaflow.Features.Text.ViewModels;
using Nexaflow.Interaction;
using Avalonia.Headless;
using Avalonia.Controls.Primitives;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the text page, on <c>text/long_lf.txt</c> of the shared samples: what the model is told of the file and of where the
/// reader is in it, that each tool does what it says to the document on the page — and to the file only once saved, with the user's
/// approval — and that finding, replacing and saving leave the page as the find bar and the buttons do.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("text-viewer-ai-act")]
public class TextAgentTests
{
    private static readonly string Sample = PageSamples.Text().Params["path"];

    private static TextViewModel ModelOf(OpenedPage page) => (TextViewModel)page.ViewModel;

    private static string[] LinesOfSample() => File.ReadAllLines(Sample);

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Text")]
    [CoversNode("text-viewer-ai-context")]
    public void TheModelIsToldTheFileAndTheLinesOnScreen_AsTheReaderMovesThroughIt() => AgentTest.OnUi(PageSamples.Text(), async page =>
    {
        var lines = LinesOfSample();

        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A text file."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'long_lf.txt'");
        StringAssert.Contains(told, $"Total lines: {ModelOf(page).LineCount}.");
        Assert.IsTrue(ModelOf(page).LineCount >= lines.Length, "the whole file is counted");
        StringAssert.Contains(told, "1\t" + lines[0]);
        Assert.IsFalse(told.Contains(lines[499]), "only what is on screen is handed over");

        // Where the reader goes is what the model is told next.
        ModelOf(page).GoToLineText = "500";
        ModelOf(page).GoToLineCommand.Execute(null);
        page.Settle();

        var afterwards = await page.AskAsync("And now?", ModelPlays.Answering("Further down."));

        StringAssert.Contains(afterwards.Instructions(), "500\t" + lines[499]);
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Text/copy_visible_text")]
    [CoversNode("text-viewer-ai-act-copy-visible-text")]
    public void CopyVisibleText_PutsTheLinesOnScreenOnTheClipboard() => AgentTest.OnUi(PageSamples.Text(), async page =>
    {
        string? placed = null;
        ModelOf(page).Shell.Clipboard.WriteAsync(Arg.Any<IDragPayload>(), Arg.Any<CancellationToken>())
                     .Returns(call =>
                     {
                         placed = call.Arg<IDragPayload>().Text();
                         return Task.FromResult(true);
                     });

        var run = await page.CalledAsync("copy_visible_text");

        run.AssertCalledOnce("copy_visible_text");
        StringAssert.Contains(run.AnswerToStep(0), "Copied");
        var lines = LinesOfSample();
        Assert.IsNotNull(placed, "something was put on the clipboard");
        StringAssert.StartsWith(placed, lines[0] + "\n" + lines[1]);
        Assert.IsFalse(placed.Contains(lines[499]), "what is on screen, not the file");
    });

    [TestMethod]
    [AgentCovers("tool:Text/read_lines")]
    [CoversNode("text-viewer-ai-act-read-lines")]
    public void ReadLines_GivesTheModelLinesBeyondTheScreen_NumberedAsTheFiles() => AgentTest.OnUi(PageSamples.Text(), async page =>
    {
        var lines = LinesOfSample();

        var run = await page.CalledAsync("read_lines", new JsonObject { ["start_line"] = 500, ["count"] = 3 });

        run.AssertCalledOnce("read_lines");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "500\t" + lines[499]);
        StringAssert.Contains(answer, "502\t" + lines[501]);
        Assert.IsFalse(answer.Contains(lines[502]), "as many as were asked for");
        StringAssert.Contains(answer, "continue at start_line 503");
    });

    [TestMethod]
    [AgentCovers("tool:Text/find_text")]
    [CoversNode("text-viewer-ai-act-find-text")]
    public void FindText_TellsTheModelTheLines_AndShowsTheReaderTheSameSearch() => AgentTest.OnUi(PageSamples.Text(), async page =>
    {
        var lines = LinesOfSample();

        var run = await page.CalledAsync("find_text", new JsonObject { ["query"] = "77" });

        run.AssertCalledOnce("find_text");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "line 77: " + lines[76]);
        Assert.IsTrue(ModelOf(page).IsFindBarOpen);
        Assert.AreEqual(1, ModelOf(page).SearchMatchCount);
        Assert.IsNotNull(ModelOf(page).Editor.Found.Query, "the match is marked on the page");

        // A case rule the model asks for is the one the page marks by.
        var cased = await page.CalledAsync("find_text", new JsonObject { ["query"] = "LOREM", ["case_sensitive"] = true });

        StringAssert.Contains(cased.AnswerToStep(0), "No matches.");
        Assert.AreEqual(0, ModelOf(page).SearchMatchCount, "and so the page shows none either");

        var patterned = await page.CalledAsync("find_text", new JsonObject { ["query"] = "^Line 9\\d\\d ", ["regex"] = true, ["max_results"] = 3 });

        StringAssert.Contains(patterned.AnswerToStep(0), "100 match(es)");
        StringAssert.Contains(patterned.AnswerToStep(0), "line 900: ");
        Assert.IsFalse(patterned.AnswerToStep(0).Contains("line 903: "), "as many as were asked for");
        Assert.AreEqual(100, ModelOf(page).SearchMatchCount);
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Text/search_page")]
    [CoversNode("text-viewer-ai-act")]
    public void SearchPage_GivesTheModelTheMatches_AndLeavesWhatTheReaderSeesAlone() => AgentTest.OnUi(PageSamples.Text(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "77" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), LinesOfSample()[76]);
        Assert.IsFalse(ModelOf(page).IsFindBarOpen, "searching to look is not searching to show");
        Assert.IsNull(ModelOf(page).Editor.Found.Query);
    });

    [TestMethod]
    [AgentCovers("tool:Text/show_search_results")]
    [CoversNode("text-viewer-ai-act")]
    public void ShowSearchResults_MarksForTheReaderTheLinesTheModelKept() => AgentTest.OnUi(PageSamples.Text(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"lorem"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me lorem.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.AreEqual(1, ModelOf(page).SearchMatchCount, "what the model kept is what the reader is now shown");
        Assert.IsNotNull(ModelOf(page).Editor.Found.Query, "marked on the page, not only counted");
    });

    // ── Changing the document ─────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Text/edit_lines")]
    [CoversNode("text-viewer-ai-act-edit-lines")]
    public void EditLines_WritesInTheDocumentOnThePage_OnceTheUserAllows_AndLeavesTheFileAlone() => AgentTest.OnUi(PageSamples.Text().OnACopy(), async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllText(path);
        var lines = LinesOfSample();
        var edit = new JsonObject { ["start_line"] = 2, ["end_line"] = 2, ["new_text"] = "SECOND\n" };

        await page.CalledAsync("edit_lines", edit, approver: new RecordingApprover { BatchResult = false });

        Assert.IsFalse(ModelOf(page).IsDirty, "a declined edit is not made");
        Assert.IsFalse(page.Context.Contains("SECOND"));

        var run = await page.CalledAsync("edit_lines", (JsonObject)edit.DeepClone());

        run.AssertCalledOnce("edit_lines");
        Assert.AreEqual(1, run.Approver.BatchRequests, "an edit is put to the user first");
        StringAssert.Contains(run.AnswerToStep(0), "Replaced lines 2");
        StringAssert.Contains(page.Context, "1\t" + lines[0] + "\n2\tSECOND\n3\t" + lines[2]);
        StringAssert.Contains(page.Context, "unsaved edits");
        Assert.IsTrue(ModelOf(page).IsEditing, "and the page is editing, as it is when the reader writes");
        Assert.AreEqual(before, File.ReadAllText(path), "the file is the user's to save");
    });

    [TestMethod]
    [AgentCovers("tool:Text/replace_in_range")]
    [CoversNode("text-viewer-ai-act-replace-in-range")]
    public void ReplaceInRange_ReplacesOnThoseLinesOnly_KeepingTheSpacesAsWritten() => AgentTest.OnUi(PageSamples.Text().OnACopy(), async page =>
    {
        var lines = LinesOfSample();

        var run = await page.CalledAsync("replace_in_range", new JsonObject
        {
            ["start_line"] = 1, ["end_line"] = 2, ["find"] = "lorem ", ["replace"] = "LOREM_ ",
        });

        run.AssertCalledOnce("replace_in_range");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), "Replaced 2 occurrence(s)");
        StringAssert.Contains(page.Context, "1\t" + lines[0].Replace("lorem ", "LOREM_ ") + "\n2\t" + lines[1].Replace("lorem ", "LOREM_ ") + "\n3\t" + lines[2]);
    });

    [TestMethod]
    [AgentCovers("tool:Text/replace_all")]
    [CoversNode("text-viewer-ai-act-replace-all")]
    public void ReplaceAll_ReplacesThroughTheWholeFile_AndSaysHowMany() => AgentTest.OnUi(PageSamples.Text().OnACopy(), async page =>
    {
        var occurrences = Regex.Matches(File.ReadAllText(Sample), "lorem").Count;

        var run = await page.CalledAsync("replace_all", new JsonObject { ["find"] = "lorem", ["replace"] = "LOREM" });

        run.AssertCalledOnce("replace_all");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), $"Replaced {occurrences} occurrence(s)");
        var text = ModelOf(page).Document.Current.ToString();
        Assert.AreEqual(occurrences, Regex.Matches(text, "LOREM").Count, "the last line as the first");
        Assert.IsFalse(text.Contains("lorem"));
    });

    [TestMethod]
    [AgentCovers("tool:Text/save_file")]
    [CoversNode("text-viewer-ai-act-save-file")]
    public void SaveFile_WritesTheFileOnceTheUserAllows_AndSaysWhenItCouldNot() => AgentTest.OnUi(PageSamples.Text().OnACopy(), async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllText(path);

        var clean = await page.CalledAsync("save_file");
        StringAssert.Contains(clean.AnswerToStep(0), "no unsaved edits");

        await page.CalledAsync("edit_lines", new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "FIRST\n" });
        await page.CalledAsync("save_file", approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, File.ReadAllText(path), "a declined save writes nothing");

        var saved = await page.CalledAsync("save_file");

        saved.AssertCalledOnce("save_file");
        Assert.AreEqual(1, saved.Approver.BatchRequests);
        StringAssert.Contains(saved.AnswerToStep(0), "Saved the file");
        Assert.IsFalse(ModelOf(page).IsDirty);
        StringAssert.StartsWith(File.ReadAllText(path), "FIRST\n");

        await page.CalledAsync("edit_lines", new JsonObject { ["start_line"] = 1, ["end_line"] = 1, ["new_text"] = "AGAIN\n" });
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var refused = await page.CalledAsync("save_file");

            StringAssert.Contains(refused.AnswerToStep(0), "did not complete", "a save that failed is never told as done");
            Assert.IsTrue(ModelOf(page).IsDirty);
            StringAssert.StartsWith(File.ReadAllText(path), "FIRST\n");
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Text/Text_FindBox")]
    [CoversNode("text-viewer-ai-act-find-text")]
    public void FindText_LeavesThePageAsTypingInTheFindBoxDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text());

        byHand.Press("Text_Find");
        byHand.Named<TextBox>("Text_FindBox").Text = "977";
        await ModelOf(byHand).Settled;
        byHand.Settle();
        await byAgent.CalledAsync("find_text", new JsonObject { ["query"] = "977" });

        Assert.AreEqual(1, ModelOf(byHand).SearchMatchCount);
        Assert.AreEqual(ModelOf(byHand).SearchMatchCount, ModelOf(byAgent).SearchMatchCount);
        Assert.AreEqual(ModelOf(byHand).FindText, ModelOf(byAgent).FindText);
        Assert.AreEqual(byHand.Context, byAgent.Context, "both are brought to the match, so the model is told the same lines");
    });

    [TestMethod]
    [AgentCovers("action:Text/Text_ReplaceAll")]
    [AgentCovers("action:Text/Text_ReplaceBox")]
    [AgentCovers("action:Text/Text_Save")]
    [CoversNode("text-viewer-ai-act-replace-all")]
    [CoversNode("text-viewer-ai-act-save-file")]
    public void ReplaceAllAndSave_WriteTheFileTheReplaceRowAndSaveButtonDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());

        byHand.Press("Text_Find");
        ((Window)TopLevel.GetTopLevel(byHand.View)!).KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        byHand.Settle();
        Assert.IsTrue(ModelOf(byHand).IsReplaceVisible, "Ctrl+H opens the replace row");
        byHand.Named<TextBox>("Text_FindBox").Text = "lorem";
        byHand.Named<TextBox>("Text_ReplaceBox").Text = "LOREM";
        await ModelOf(byHand).Settled;
        byHand.Press("Text_ReplaceAll");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsDirty, "every match is replaced");
        byHand.Press("Text_Save");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsDirty, "the file is saved");

        await byAgent.CalledAsync("replace_all", new JsonObject { ["find"] = "lorem", ["replace"] = "LOREM" });
        await byAgent.CalledAsync("save_file");

        CollectionAssert.AreEqual(File.ReadAllBytes(ModelOf(byHand).FilePath), File.ReadAllBytes(ModelOf(byAgent).FilePath),
                                  "the two leave the same file");
        StringAssert.Contains(File.ReadAllText(ModelOf(byAgent).FilePath), "LOREM");
        Assert.AreEqual(ModelOf(byHand).IsEditing, ModelOf(byAgent).IsEditing);
    });

    // ── Moving about and showing the page differently ─────────────────────────

    /// <summary>What the model is told of the page, with the file's own place in it left out — two copies of one sample sit in places of their own.</summary>
    private static string Anonymous(OpenedPage page) => page.Context.Replace(ModelOf(page).FilePath, "<file>");

    [TestMethod]
    [AgentCovers("tool:Text/go_to_line")]
    [AgentCovers("action:Text/Text_GoToLine")]
    [AgentCovers("action:Text/Text_GoToLineBox")]
    [AgentCovers("action:Text/Text_GoToLineGo")]
    [CoversNode("text-viewer-ai-act-go-to-line")]
    public void GoToLine_LeavesThePageAsTheGoToLineBoxDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text());

        byHand.Press("Text_GoToLine");
        byHand.TypeInto("Text_GoToLineBox", "500");
        byHand.Press("Text_GoToLineGo");
        var run = await byAgent.CalledAsync("go_to_line", new JsonObject { ["line"] = 500 });

        run.AssertCalledOnce("go_to_line");
        StringAssert.Contains(byAgent.Context, "500\t" + LinesOfSample()[499]);
        Assert.AreEqual(ModelOf(byHand).Editor.Caret, ModelOf(byAgent).Editor.Caret);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var past = await byAgent.CalledAsync("go_to_line", new JsonObject { ["line"] = 0 });
        StringAssert.Contains(past.AnswerToStep(0), "Give a line");
    });

    [TestMethod]
    [AgentCovers("tool:Text/set_view_options")]
    [AgentCovers("action:Text/Text_WordWrap")]
    [AgentCovers("action:Text/Text_LineNumbers")]
    [AgentCovers("action:Text/Text_Monitor")]
    [CoversNode("text-viewer-ai-act-set-view-options")]
    public void SetViewOptions_LeavesThePageAsTheToolbarTogglesDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text());

        byHand.Toggle("Text_WordWrap");
        byHand.Toggle("Text_LineNumbers");
        byHand.Press("Text_Monitor");
        var run = await byAgent.CalledAsync("set_view_options", new JsonObject { ["word_wrap"] = true, ["line_numbers"] = false, ["follow_changes"] = false });

        run.AssertCalledOnce("set_view_options");
        Assert.IsTrue(ModelOf(byAgent).WordWrap);
        Assert.IsFalse(ModelOf(byAgent).ShowLineNumbers);
        Assert.IsFalse(ModelOf(byAgent).IsMonitoring);
        Assert.AreEqual(ModelOf(byHand).WordWrap, ModelOf(byAgent).WordWrap);
        Assert.AreEqual(ModelOf(byHand).ShowLineNumbers, ModelOf(byAgent).ShowLineNumbers);
        Assert.AreEqual(ModelOf(byHand).IsMonitoring, ModelOf(byAgent).IsMonitoring);
        Assert.AreEqual(byHand.Named<ToggleButton>("Text_WordWrap").IsChecked, byAgent.Named<ToggleButton>("Text_WordWrap").IsChecked, "the toggle shows what the assistant chose");
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Text/set_encoding")]
    [AgentCovers("action:Text/Text_Encoding")]
    [CoversNode("text-viewer-ai-act-set-encoding")]
    public void SetEncoding_LeavesThePageAsTheSelectorDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text());

        byHand.Pick("Text_Encoding", ModelOf(byHand).AvailableEncodings.Single(option => option.Name == "Latin-1"));
        await ModelOf(byHand).Settled;
        var run = await byAgent.CalledAsync("set_encoding", new JsonObject { ["encoding"] = "latin1" });

        run.AssertCalledOnce("set_encoding");
        Assert.AreEqual("Latin-1", ModelOf(byAgent).SelectedEncoding.Name);
        Assert.AreEqual(ModelOf(byHand).SelectedEncoding.Name, ModelOf(byAgent).SelectedEncoding.Name);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var unknown = await byAgent.CalledAsync("set_encoding", new JsonObject { ["encoding"] = "klingon" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown encoding");
    });

    [TestMethod]
    [AgentCovers("tool:Text/step_through_matches")]
    [AgentCovers("action:Text/Text_FindNext")]
    [AgentCovers("action:Text/Text_FindPrevious")]
    [CoversNode("text-viewer-ai-act-step-through-matches")]
    public void StepThroughMatches_LeavesThePageAsTheNextAndPreviousButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text());

        var none = await byAgent.CalledAsync("step_through_matches");
        StringAssert.Contains(none.AnswerToStep(0), "No search is showing");

        byHand.Press("Text_Find");
        byHand.Named<TextBox>("Text_FindBox").Text = "lorem";
        await ModelOf(byHand).Settled;
        byHand.Settle();
        await byAgent.CalledAsync("find_text", new JsonObject { ["query"] = "lorem" });

        byHand.Press("Text_FindNext");
        byHand.Press("Text_FindNext");
        await byAgent.CalledAsync("step_through_matches");
        await byAgent.CalledAsync("step_through_matches", new JsonObject { ["direction"] = "next" });
        Assert.AreEqual(ModelOf(byHand).Editor.Caret, ModelOf(byAgent).Editor.Caret);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Press("Text_FindPrevious");
        var back = await byAgent.CalledAsync("step_through_matches", new JsonObject { ["direction"] = "previous" });

        back.AssertCalledOnce("step_through_matches");
        Assert.AreEqual(ModelOf(byHand).Editor.Caret, ModelOf(byAgent).Editor.Caret);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    // ── Editing as the buttons do ─────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Text/set_editing")]
    [AgentCovers("action:Text/Text_EditToggle")]
    [CoversNode("text-viewer-ai-act-set-editing")]
    public void SetEditing_LeavesThePageAsTheEditButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());

        byHand.Press("Text_EditToggle");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsEditing, "editing starts");
        var run = await byAgent.CalledAsync("set_editing", new JsonObject { ["editing"] = true });

        run.AssertCalledOnce("set_editing");
        Assert.IsTrue(ModelOf(byAgent).IsEditing);
        Assert.AreEqual(ModelOf(byHand).IsEditing, ModelOf(byAgent).IsEditing);
        Assert.AreEqual(Anonymous(byHand), Anonymous(byAgent));

        byHand.Press("Text_EditToggle");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsEditing, "editing stops");
        var stopped = await byAgent.CalledAsync("set_editing", new JsonObject { ["editing"] = false });

        StringAssert.Contains(stopped.AnswerToStep(0), "Stopped editing");
        Assert.IsFalse(ModelOf(byAgent).IsEditing);
        Assert.AreEqual(Anonymous(byHand), Anonymous(byAgent));
    });

    [TestMethod]
    [AgentCovers("tool:Text/undo")]
    [AgentCovers("tool:Text/redo")]
    [AgentCovers("action:Text/Text_Undo")]
    [AgentCovers("action:Text/Text_Redo")]
    [CoversNode("text-viewer-ai-act-undo")]
    [CoversNode("text-viewer-ai-act-redo")]
    public void UndoAndRedo_LeaveTheDocumentAsTheButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());
        var edit = new JsonObject { ["start_line"] = 2, ["end_line"] = 2, ["new_text"] = "SECOND\n" };

        var nothing = await byAgent.CalledAsync("undo");
        StringAssert.Contains(nothing.AnswerToStep(0), "nothing to take back");

        await byHand.CalledAsync("edit_lines", (JsonObject)edit.DeepClone());
        await byAgent.CalledAsync("edit_lines", (JsonObject)edit.DeepClone());
        var written = ModelOf(byAgent).Document.Current.ToString();
        StringAssert.Contains(written, "SECOND");

        byHand.Press("Text_Undo");
        var undone = await byAgent.CalledAsync("undo");

        undone.AssertCalledOnce("undo");
        Assert.IsFalse(ModelOf(byAgent).Document.Current.ToString().Contains("SECOND"));
        Assert.AreEqual(ModelOf(byHand).Document.Current.ToString(), ModelOf(byAgent).Document.Current.ToString());
        Assert.AreEqual(Anonymous(byHand), Anonymous(byAgent));

        byHand.Press("Text_Redo");
        var redone = await byAgent.CalledAsync("redo");

        redone.AssertCalledOnce("redo");
        Assert.AreEqual(written, ModelOf(byAgent).Document.Current.ToString());
        Assert.AreEqual(ModelOf(byHand).Document.Current.ToString(), ModelOf(byAgent).Document.Current.ToString());
        Assert.AreEqual(Anonymous(byHand), Anonymous(byAgent));
    });

    // ── Writing beside the file ───────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Text/split_file")]
    [AgentCovers("action:Text/Text_SplitNow")]
    [AgentCovers("action:Text/Text_SplitMode")]
    [AgentCovers("action:Text/Text_SplitValue")]
    [CoversNode("text-viewer-ai-act-split-file")]
    public void SplitFile_WritesThePartsTheSplitPanelDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Text().OnACopy());
        var handDirectory  = Path.GetDirectoryName(ModelOf(byHand).FilePath)!;
        var agentDirectory = Path.GetDirectoryName(ModelOf(byAgent).FilePath)!;
        var before = Directory.GetFiles(agentDirectory).Length;

        var declined = await byAgent.CalledAsync("split_file", new JsonObject { ["mode"] = "lines", ["value"] = "100" }, approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, Directory.GetFiles(agentDirectory).Length, "a declined split writes nothing");

        byHand.Press("Text_SplitToggle");
        byHand.Pick("Text_SplitMode", ModelOf(byHand).SplitModes[0]);
        byHand.TypeInto("Text_SplitValue", "100");
        byHand.Press("Text_SplitNow");
    var parts = (int)Math.Ceiling(LinesOfSample().Length / 100.0);
    await byHand.SettleUntilAsync(() => Directory.GetFiles(handDirectory).Length == before + parts, "the parts are written");

        var run = await byAgent.CalledAsync("split_file", new JsonObject { ["mode"] = "lines", ["value"] = "100" });

        run.AssertCalledOnce("split_file");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        await byAgent.SettleUntilAsync(() => Directory.GetFiles(agentDirectory).Length == before + parts, "the parts are written");
        CollectionAssert.AreEqual(Directory.GetFiles(handDirectory).Select(Path.GetFileName).Order().ToArray(),
                                  Directory.GetFiles(agentDirectory).Select(Path.GetFileName).Order().ToArray(), "the two leave the same parts");

        var bad = await byAgent.CalledAsync("split_file", new JsonObject { ["mode"] = "lines", ["value"] = "-1" });
        Assert.IsTrue(bad.AnswerToStep(0).Length > 0);
    });
}
