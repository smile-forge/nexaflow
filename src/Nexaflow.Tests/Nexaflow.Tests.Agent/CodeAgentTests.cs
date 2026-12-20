using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Code.ViewModels;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the code page, on <c>code/hello.cs</c> of the shared samples: what the model is told of the file, that each tool does
/// what it says to the document on the page — and to the file only once saved, with the user's approval — and that saving leaves the
/// file as the Save button does.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("code-ai-act")]
public class CodeAgentTests
{
    private static readonly string Sample = PageSamples.Code().Params["path"];

    private static CodeViewModel ModelOf(OpenedPage page) => (CodeViewModel)page.ViewModel;

    private static string Text(OpenedPage page) => ModelOf(page).Document.Current.ToString();

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Code")]
    [CoversNode("code-ai-context")]
    public void TheModelIsToldWhatTheFileIs_AndWhatIsWrittenInIt() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A greeter."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'hello.cs'");
        StringAssert.Contains(told, "public sealed class Greeter : GreeterBase");
        StringAssert.Contains(told, "public static void Main()", "to the end of a file this short");

        // What the user writes is what the model is told next.
        ModelOf(page).Document.Write(ContentChange.Write(0, 0, "// written by hand\n"));
        page.Settle();

        var afterwards = await page.AskAsync("And now?", ModelPlays.Answering("A comment."));

        StringAssert.Contains(afterwards.Instructions(), "// written by hand");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Code/get_editor_text")]
    [CoversNode("code-ai-act-get-editor-text")]
    public void GetEditorText_GivesTheModelTheWholeDocument_AsItStands() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        ModelOf(page).Document.Write(ContentChange.Write(0, 0, "// not yet saved\n"));

        var run = await page.CalledAsync("get_editor_text");

        run.AssertCalledOnce("get_editor_text");
        StringAssert.Contains(run.AnswerToStep(0), "// not yet saved\n" + File.ReadAllText(Sample).TrimEnd());
    });

    [TestMethod]
    [AgentCovers("tool:Code/get_syntax_tree")]
    [CoversNode("code-ai-act-get-syntax-tree")]
    public void GetSyntaxTree_GivesTheModelTheParseOfTheDocument() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        var run = await page.CalledAsync("get_syntax_tree");

        run.AssertCalledOnce("get_syntax_tree");
        StringAssert.Contains(run.AnswerToStep(0), "class_declaration");
        StringAssert.Contains(run.AnswerToStep(0), "method_declaration");
    });

    [TestMethod]
    [AgentCovers("tool:Code/list_declarations")]
    [CoversNode("code-ai-act")]
    public void ListDeclarations_GivesTheModelTheMembersAndHowToAddressThem() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        var run = await page.CalledAsync("list_declarations");

        run.AssertCalledOnce("list_declarations");
        StringAssert.Contains(run.AnswerToStep(0), "T:Greeter/M:Greet");
        StringAssert.Contains(run.AnswerToStep(0), "T:GreeterBase/M:OnGreeted");
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Code/search_page")]
    [CoversNode("code-ai-act")]
    public void SearchPage_GivesTheModelTheMatches_AndLeavesWhatTheUserSeesAlone() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "GreetAll" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "public IEnumerable<string> GreetAll");
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
        Assert.IsNull(ModelOf(page).Editor.Found.Query);
    });

    [TestMethod]
    [AgentCovers("tool:Code/show_search_results")]
    [CoversNode("code-ai-act")]
    public void ShowSearchResults_MarksForTheUserTheLinesTheModelKept() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Greeted"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me Greeted.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.AreEqual(1, ModelOf(page).SearchMatchCount, "what the model kept is what the user is now shown");
        Assert.IsNotNull(ModelOf(page).Editor.Found.Query, "marked on the page, not only counted");
    });

    // ── Changing the document ─────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Code/edit_declaration")]
    [CoversNode("code-ai-act")]
    public void EditDeclaration_ChangesThatMemberOnThePage_OnceTheUserAllows() => AgentTest.OnUi(PageSamples.Code().OnACopy(), async page =>
    {
        var before = Text(page);
        var edit = new JsonObject
        {
            ["ast_path"] = "T:Greeter/M:Greet", ["op"] = "substitute", ["find"] = "{_prefix}, {name}!", ["text"] = "{_prefix} to {name}.",
        };

        await page.CalledAsync("edit_declaration", edit, approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, Text(page), "a declined edit is not made");

        var run = await page.CalledAsync("edit_declaration", (JsonObject)edit.DeepClone());

        run.AssertCalledOnce("edit_declaration");
        Assert.AreEqual(1, run.Approver.BatchRequests, "an edit is put to the user first");
        Assert.AreEqual(before.Replace("{_prefix}, {name}!", "{_prefix} to {name}."), Text(page), "that member and nothing else");
        Assert.IsTrue(ModelOf(page).IsDirty);
        Assert.AreEqual(before, File.ReadAllText(ModelOf(page).FilePath), "the file is the user's to save");
    });

    [TestMethod]
    [AgentCovers("tool:Code/set_editor_text")]
    [CoversNode("code-ai-act-set-editor-text")]
    public void SetEditorText_ReplacesTheDocument_AsOneStepToTakeBack() => AgentTest.OnUi(PageSamples.Code().OnACopy(), async page =>
    {
        var before = Text(page);

        var run = await page.CalledAsync("set_editor_text", new JsonObject { ["text"] = "class A\n{\n}\n" });

        run.AssertCalledOnce("set_editor_text");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual("class A\n{\n}\n", Text(page));
        Assert.IsTrue(ModelOf(page).IsDirty);
        Assert.IsTrue(ModelOf(page).Document.CanUndo, "the user can take it back");
        Assert.AreEqual(before, File.ReadAllText(ModelOf(page).FilePath));
    });

    [TestMethod]
    [AgentCovers("tool:Code/replace_all")]
    [CoversNode("code-ai-act-replace-all")]
    public void ReplaceAll_ReplacesThroughTheDocument_KeepingTheSpacesAsWritten() => AgentTest.OnUi(PageSamples.Code().OnACopy(), async page =>
    {
        var before = Text(page);
        var occurrences = Regex.Matches(before, "public ").Count;

        var run = await page.CalledAsync("replace_all", new JsonObject
        {
            ["find"] = "public ", ["replace"] = "internal ", ["case_sensitive"] = true,
        });

        run.AssertCalledOnce("replace_all");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), $"Replaced {occurrences} occurrence(s)");
        Assert.AreEqual(before.Replace("public ", "internal "), Text(page));
    });

    [TestMethod]
    [AgentCovers("tool:Code/save_file")]
    [CoversNode("code-ai-act-save-file")]
    public void SaveFile_WritesTheFileOnceTheUserAllows_AndSaysWhenItCouldNot() => AgentTest.OnUi(PageSamples.Code().OnACopy(), async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllText(path);

        var clean = await page.CalledAsync("save_file");
        StringAssert.Contains(clean.AnswerToStep(0), "no unsaved edits");

        await page.CalledAsync("replace_all", new JsonObject { ["find"] = "Demo", ["replace"] = "Saved" });
        await page.CalledAsync("save_file", approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, File.ReadAllText(path), "a declined save writes nothing");

        var saved = await page.CalledAsync("save_file");

        saved.AssertCalledOnce("save_file");
        StringAssert.Contains(saved.AnswerToStep(0), "Saved hello.cs");
        Assert.IsFalse(ModelOf(page).IsDirty);
        StringAssert.Contains(File.ReadAllText(path), "namespace Saved;");

        await page.CalledAsync("replace_all", new JsonObject { ["find"] = "Saved", ["replace"] = "Again" });
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var refused = await page.CalledAsync("save_file");

            StringAssert.Contains(refused.AnswerToStep(0), "did not complete", "a save that failed is never told as done");
            Assert.IsTrue(ModelOf(page).IsDirty);
            StringAssert.Contains(File.ReadAllText(path), "namespace Saved;");
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Code/Editor_Save")]
    [CoversNode("code-ai-act-save-file")]
    public void SaveFile_WritesTheFileTheSaveButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Code().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Code().OnACopy());

        foreach (var page in new[] { byHand, byAgent })
        {
            ModelOf(page).Document.Write(ContentChange.Write(0, 0, "// edited\n"));
            page.Settle();
        }

        byHand.Press("Editor_Save");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsDirty, "the file is saved");
        await byAgent.CalledAsync("save_file");

        Assert.IsFalse(ModelOf(byAgent).IsDirty);
        CollectionAssert.AreEqual(File.ReadAllBytes(ModelOf(byHand).FilePath), File.ReadAllBytes(ModelOf(byAgent).FilePath),
                                  "the two leave the same file");
        StringAssert.StartsWith(File.ReadAllText(ModelOf(byAgent).FilePath), "// edited\n");
    });

    // ── What the model is told of the editor's state ──────────────────────────

    [TestMethod]
    [AgentCovers("context:Code")]
    [CoversNode("code-ai-context")]
    public void TheModelIsToldHowTheFileIsRead_AndWhetherItHasUnsavedEdits() => AgentTest.OnUi(PageSamples.Code(), async page =>
    {
        var clean = await page.AskAsync("State?", ModelPlays.Answering("Clean."));
        StringAssert.Contains(clean.Instructions(), "Encoding: UTF-8. Line endings: ");
        Assert.IsFalse(clean.Instructions().Contains("Unsaved edits."));

        ModelOf(page).Document.Write(ContentChange.Write(0, 0, "// written by hand\n"));
        page.Settle();

        var written = await page.AskAsync("And now?", ModelPlays.Answering("Written."));
        StringAssert.Contains(written.Instructions(), "Unsaved edits.");
    });

    // ── How the page shows and reads the file ─────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Code/set_view_options")]
    [AgentCovers("action:Code/Editor_LineNumbers")]
    [AgentCovers("action:Code/Editor_Whitespace")]
    [CoversNode("code-ai-act-set-view-options")]
    public void SetViewOptions_LeavesThePageAsTheToolbarTogglesDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Code());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Code());

        byHand.Toggle("Editor_LineNumbers");
        byHand.Toggle("Editor_Whitespace");
        var run = await byAgent.CalledAsync("set_view_options", new JsonObject { ["line_numbers"] = false, ["whitespace"] = true });

        run.AssertCalledOnce("set_view_options");
        Assert.IsFalse(ModelOf(byAgent).ShowLineNumbers);
        Assert.IsTrue(ModelOf(byAgent).ShowWhitespace);
        Assert.AreEqual(ModelOf(byHand).ShowLineNumbers, ModelOf(byAgent).ShowLineNumbers);
        Assert.AreEqual(ModelOf(byHand).ShowWhitespace, ModelOf(byAgent).ShowWhitespace);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Code/set_encoding")]
    [AgentCovers("action:Code/Editor_Encoding")]
    [CoversNode("code-ai-act-set-encoding")]
    public void SetEncoding_LeavesThePageAsTheSelectorDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Code());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Code());

        byHand.Pick("Editor_Encoding", ModelOf(byHand).AvailableEncodings.Single(option => option.Name == "Latin-1"));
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
    [AgentCovers("tool:Code/set_line_endings")]
    [AgentCovers("action:Code/Editor_Eol")]
    [CoversNode("code-ai-act-set-line-endings")]
    public void SetLineEndings_LeavesThePageAsTheSelectorDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Code());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Code());

        byHand.Pick("Editor_Eol", ModelOf(byHand).AvailableEols.Single(option => option.Name == "CRLF"));
        var run = await byAgent.CalledAsync("set_line_endings", new JsonObject { ["line_endings"] = "crlf" });

        run.AssertCalledOnce("set_line_endings");
        Assert.AreEqual("CRLF", ModelOf(byAgent).SelectedEol.Name);
        Assert.AreEqual(ModelOf(byHand).SelectedEol.Name, ModelOf(byAgent).SelectedEol.Name);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Code/run_editor_command")]
    [AgentCovers("action:Code/Editor_LineCommands")]
    [CoversNode("code-ai-act-run-editor-command")]
    public void RunEditorCommand_LeavesTheDocumentAsTheLinesMenuDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Code());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Code());
        var before = Text(byAgent);
        var convert = new JsonObject { ["command"] = "Convert to CRLF" };

        await byAgent.CalledAsync("run_editor_command", convert, approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, Text(byAgent), "a declined command changes nothing");

        ModelOf(byHand).LineCommands.Single(command => command.Name == "Convert to CRLF").Run.Execute(null);
        byHand.Settle();
        var run = await byAgent.CalledAsync("run_editor_command", (JsonObject)convert.DeepClone());

        run.AssertCalledOnce("run_editor_command");
        Assert.AreEqual(1, run.Approver.BatchRequests, "a command that rewrites the document is put to the user first");
        Assert.AreNotEqual(before, Text(byAgent));
        Assert.AreEqual(Text(byHand), Text(byAgent));
        Assert.AreEqual(ModelOf(byHand).LineEndingLabel, ModelOf(byAgent).LineEndingLabel);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var sum = await byAgent.CalledAsync("run_editor_command", new JsonObject { ["command"] = "MD5 of document" });
        Assert.AreEqual(0, sum.Approver.BatchRequests, "a checksum only reads");
        StringAssert.Contains(sum.AnswerToStep(0), "MD5: ");

        var unknown = await byAgent.CalledAsync("run_editor_command", new JsonObject { ["command"] = "Explode" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown command");
    });
}
