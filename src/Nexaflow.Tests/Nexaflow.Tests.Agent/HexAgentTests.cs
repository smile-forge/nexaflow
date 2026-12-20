using System.Text.Json.Nodes;

using Avalonia.Controls;
using Avalonia.Input;

using Nexaflow.Features.Hex.Models;
using Nexaflow.Features.Hex.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the hex page, on <c>binary/png_header.bin</c> (33 bytes) of the shared samples: what the model is told of the file and
/// of where the user is in it, that each tool does what it says to the page — and to the file only once saved, with the user's
/// approval — and that going to an offset, choosing an encoding, overwriting and saving leave the page as the user's own controls do.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("hex-ai-act")]
public class HexAgentTests
{
    private static HexViewModel ModelOf(OpenedPage page) => (HexViewModel)page.ViewModel;

    private static byte[] Bytes(OpenedPage page, long offset, int count) => ModelOf(page).Buffer.ReadRange(offset, count);

    private static void GoToByHand(OpenedPage page, string offset)
    {
        page.Named<TextBox>("Hex_Goto").Text = offset;
        page.Press("Hex_GotoGo");
    }

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Hex")]
    [CoversNode("hex-ai-context")]
    public void TheModelIsToldWhatTheFileIs_AndWhereTheUserIs() => AgentTest.OnUi(PageSamples.Hex(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A picture's header."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "png_header.bin");
        StringAssert.Contains(told, "(33 bytes)");
        StringAssert.Contains(told, "Edit mode: ReadOnly");

        GoToByHand(page, "0x10");

        var afterwards = await page.AskAsync("And now?", ModelPlays.Answering("Further in."));

        StringAssert.Contains(afterwards.Instructions(), "Cursor: 0x10 (16)");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Hex/read_bytes")]
    [CoversNode("hex-ai-act-read-bytes")]
    public void ReadBytes_GivesTheModelTheBytesAsHexAndText() => AgentTest.OnUi(PageSamples.Hex(), async page =>
    {
        var run = await page.CalledAsync("read_bytes", new JsonObject { ["offset"] = "0", ["length"] = 16 });

        run.AssertCalledOnce("read_bytes");
        StringAssert.Contains(run.AnswerToStep(0), "89 50 4E 47 0D 0A 1A 0A");
        StringAssert.Contains(run.AnswerToStep(0), "IHDR");

        var beyond = await page.CalledAsync("read_bytes", new JsonObject { ["offset"] = "0x100" });
        StringAssert.Contains(beyond.AnswerToStep(0), "outside the file");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/find_bytes")]
    [CoversNode("hex-ai-act-find-bytes")]
    public void FindBytes_TellsTheModelWhereAPatternStands() => AgentTest.OnUi(PageSamples.Hex(), async page =>
    {
        var text = await page.CalledAsync("find_bytes", new JsonObject { ["pattern"] = "IHDR", ["type"] = "text" });

        text.AssertCalledOnce("find_bytes");
        StringAssert.Contains(text.AnswerToStep(0), "0xC (12)");

        var hex = await page.CalledAsync("find_bytes", new JsonObject { ["pattern"] = "89 50 4E 47" });
        StringAssert.Contains(hex.AnswerToStep(0), "0x0 (0)");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/get_selection")]
    [CoversNode("hex-ai-act-get-selection")]
    public void GetSelection_TellsTheModelWhatTheUserHasSelected() => AgentTest.OnUi(PageSamples.Hex(), async page =>
    {
        ModelOf(page).SetSelection(1, 3);

        var run = await page.CalledAsync("get_selection");

        run.AssertCalledOnce("get_selection");
        StringAssert.Contains(run.AnswerToStep(0), "Selection: 0x1-0x3 (3 bytes)");
        StringAssert.Contains(run.AnswerToStep(0), "50 4E 47");
    });

    // ── Moving about and reading differently ──────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Hex/goto_offset")]
    [CoversNode("hex-ai-act-goto-offset")]
    public void GotoOffset_MovesTheUsersCursor() => AgentTest.OnUi(PageSamples.Hex(), async page =>
    {
        var run = await page.CalledAsync("goto_offset", new JsonObject { ["offset"] = "0x10" });

        run.AssertCalledOnce("goto_offset");
        Assert.AreEqual(16, ModelOf(page).CursorOffset);
        StringAssert.Contains(page.Context, "Cursor: 0x10 (16)");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/select_range")]
    [CoversNode("hex-ai-act-select-range")]
    public void SelectRange_SelectsThoseBytesOnThePage() => AgentTest.OnUi(PageSamples.Hex(), async page =>
    {
        var run = await page.CalledAsync("select_range", new JsonObject { ["offset"] = "1", ["length"] = 3 });

        run.AssertCalledOnce("select_range");
        Assert.AreEqual(1, ModelOf(page).SelectionStart);
        Assert.AreEqual(3, ModelOf(page).SelectionLength);
        StringAssert.Contains(page.Context, "Selection: 0x1-0x3 (3 bytes)");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/set_encoding")]
    [AgentCovers("action:Hex/Hex_Encoding")]
    [CoversNode("hex-ai-act-set-encoding")]
    public void SetEncoding_LeavesThePageAsTheSelectorDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex());

        byHand.Named<ComboBox>("Hex_Encoding").SelectedItem = HexEncodingOption.For(HexEncoding.Utf16LE);
        byHand.Settle();
        var run = await byAgent.CalledAsync("set_encoding", new JsonObject { ["encoding"] = "utf16le" });

        run.AssertCalledOnce("set_encoding");
        Assert.AreEqual(HexEncoding.Utf16LE, ModelOf(byAgent).Encoding);
        Assert.AreEqual(ModelOf(byHand).Encoding, ModelOf(byAgent).Encoding);
        Assert.AreEqual(ModelOf(byHand).ResolvedEncoding, ModelOf(byAgent).ResolvedEncoding);
        Assert.AreSame(byHand.Named<ComboBox>("Hex_Encoding").SelectedItem, byAgent.Named<ComboBox>("Hex_Encoding").SelectedItem,
                       "the selector shows what the assistant chose");
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    // ── Changing the file ─────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Hex/overwrite_bytes")]
    [CoversNode("hex-ai-act-overwrite-bytes")]
    public void OverwriteBytes_WritesInTheBufferOnThePage_OnceTheUserAllows() => AgentTest.OnUi(PageSamples.Hex().OnACopy(), async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllBytes(path);
        var write = new JsonObject { ["offset"] = "0", ["bytes"] = "00 11" };

        await page.CalledAsync("overwrite_bytes", write, approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(ModelOf(page).IsModified, "a declined edit is not made");

        var run = await page.CalledAsync("overwrite_bytes", (JsonObject)write.DeepClone());

        run.AssertCalledOnce("overwrite_bytes");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x11 }, Bytes(page, 0, 2));
        Assert.AreEqual(before.Length, (int)ModelOf(page).Buffer.VirtualLength, "overwriting does not lengthen the file");
        StringAssert.Contains(page.Context, "unsaved edits");
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path), "the file is the user's to save");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/save")]
    [CoversNode("hex-ai-act-save")]
    public void Save_WritesTheFileOnceTheUserAllows() => AgentTest.OnUi(PageSamples.Hex().OnACopy(), async page =>
    {
        var path = ModelOf(page).FilePath;
        var before = File.ReadAllBytes(path);

        var clean = await page.CalledAsync("save");
        StringAssert.Contains(clean.AnswerToStep(0), "no unsaved edits");

        await page.CalledAsync("overwrite_bytes", new JsonObject { ["offset"] = "0", ["bytes"] = "00 11" });
        await page.CalledAsync("save", approver: new RecordingApprover { BatchResult = false });
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path), "a declined save writes nothing");

        var saved = await page.CalledAsync("save");

        saved.AssertCalledOnce("save");
        Assert.AreEqual(1, saved.Approver.BatchRequests);
        StringAssert.Contains(saved.AnswerToStep(0), "Saved all edits");
        Assert.IsFalse(ModelOf(page).IsModified);
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x11 }.Concat(before.Skip(2)).ToArray(), File.ReadAllBytes(path));
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Hex/Hex_Goto")]
    [AgentCovers("action:Hex/Hex_GotoGo")]
    [CoversNode("hex-ai-act-goto-offset")]
    public void GotoOffset_LeavesThePageAsTheGoToBoxDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex());

        GoToByHand(byHand, "0x10");
        await byAgent.CalledAsync("goto_offset", new JsonObject { ["offset"] = "0x10" });

        Assert.AreEqual(16, ModelOf(byHand).CursorOffset);
        Assert.AreEqual(ModelOf(byHand).CursorOffset, ModelOf(byAgent).CursorOffset);
        Assert.AreEqual(ModelOf(byHand).SelectionStart, ModelOf(byAgent).SelectionStart);
        Assert.AreEqual(ModelOf(byHand).SelectionLength, ModelOf(byAgent).SelectionLength);
        Assert.AreEqual(ModelOf(byHand).TopRow, ModelOf(byAgent).TopRow);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("action:Hex/Hex_ModeOverwrite")]
    [AgentCovers("action:Hex/Hex_Save")]
    [CoversNode("hex-ai-act-overwrite-bytes")]
    [CoversNode("hex-ai-act-save")]
    public void OverwriteAndSave_WriteTheFileTypingOverTheBytesAndSavingDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());

        var overwrite = byHand.Named<RadioButton>("Hex_ModeOverwrite");
        overwrite.Command!.Execute(overwrite.CommandParameter);
        GoToByHand(byHand, "0x0");
        var grid = byHand.Named<Control>("Hex_Bytes");
        foreach (var digit in "0011") grid.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = digit.ToString() });
        byHand.Settle();
        byHand.Press("Hex_Save");
        await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsModified, "the file is saved");

        await byAgent.CalledAsync("overwrite_bytes", new JsonObject { ["offset"] = "0", ["bytes"] = "00 11" });
        await byAgent.CalledAsync("save");

        var user = File.ReadAllBytes(ModelOf(byHand).FilePath);
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x11 }, user.Take(2).ToArray(), "the digits typed are the bytes saved");
        CollectionAssert.AreEqual(user, File.ReadAllBytes(ModelOf(byAgent).FilePath), "the two leave the same file");
    });

    /// <summary>What the model is told of the page, with the file's own place in it left out — two copies of one sample sit in places of their own.</summary>
    private static string Anonymous(OpenedPage page) => page.Context.Replace(ModelOf(page).FilePath, "<file>");

    // ── The toolbar beside the bytes ──────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Hex/set_edit_mode")]
    [AgentCovers("action:Hex/Hex_EditMode")]
    [AgentCovers("action:Hex/Hex_ModeReadOnly")]
    [CoversNode("hex-ai-act-set-edit-mode")]
    public void SetEditMode_LeavesThePageAsTheModeButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex());

    var insert = byHand.Named<RadioButton>("Hex_EditMode");
        insert.Command!.Execute(insert.CommandParameter);
        byHand.Settle();
        var run = await byAgent.CalledAsync("set_edit_mode", new JsonObject { ["mode"] = "insert" });

        run.AssertCalledOnce("set_edit_mode");
        Assert.IsTrue(ModelOf(byAgent).IsInsert);
        Assert.AreEqual(ModelOf(byHand).EditMode, ModelOf(byAgent).EditMode);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains(byAgent.Context, "Edit mode: Insert");

    var readOnly = byHand.Named<RadioButton>("Hex_ModeReadOnly");
        readOnly.Command!.Execute(readOnly.CommandParameter);
        byHand.Settle();
        await byAgent.CalledAsync("set_edit_mode", new JsonObject { ["mode"] = "readonly" });

        Assert.IsTrue(ModelOf(byAgent).IsReadOnly);
        Assert.AreEqual(ModelOf(byHand).EditMode, ModelOf(byAgent).EditMode);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var unknown = await byAgent.CalledAsync("set_edit_mode", new JsonObject { ["mode"] = "wild" });
        StringAssert.Contains(unknown.AnswerToStep(0), "readonly, overwrite or insert");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/undo")]
    [AgentCovers("tool:Hex/redo")]
    [AgentCovers("action:Hex/Hex_Undo")]
    [AgentCovers("action:Hex/Hex_Redo")]
    [CoversNode("hex-ai-act-undo")]
    [CoversNode("hex-ai-act-redo")]
    public void UndoAndRedo_LeaveTheBytesAsTheButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        var write = new JsonObject { ["offset"] = "0", ["bytes"] = "00 11" };

        var nothing = await byAgent.CalledAsync("undo");
        StringAssert.Contains(nothing.AnswerToStep(0), "nothing to take back");

        await byHand.CalledAsync("overwrite_bytes", (JsonObject)write.DeepClone());
        await byAgent.CalledAsync("overwrite_bytes", (JsonObject)write.DeepClone());
        byHand.Settle();

        byHand.Press("Hex_Undo");
        var undone = await byAgent.CalledAsync("undo");

        undone.AssertCalledOnce("undo");
        CollectionAssert.AreEqual(Bytes(byHand, 0, 2), Bytes(byAgent, 0, 2));
        Assert.AreEqual(0x50, Bytes(byAgent, 1, 1)[0], "the last byte written is the file's again: an edit is taken back a byte at a time");
        Assert.AreEqual(ModelOf(byHand).IsModified, ModelOf(byAgent).IsModified);
        Assert.AreEqual(Anonymous(byHand), Anonymous(byAgent));

        byHand.Press("Hex_Redo");
        var redone = await byAgent.CalledAsync("redo");

        redone.AssertCalledOnce("redo");
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x11 }, Bytes(byAgent, 0, 2));
        CollectionAssert.AreEqual(Bytes(byHand, 0, 2), Bytes(byAgent, 0, 2));
        Assert.AreEqual(Anonymous(byHand), Anonymous(byAgent));
    });

    [TestMethod]
    [AgentCovers("tool:Hex/show_decoded_pane")]
    [AgentCovers("action:Hex/Hex_EvalPane")]
    [CoversNode("hex-ai-act-show-decoded-pane")]
    public void ShowDecodedPane_LeavesThePageAsTheToolbarToggleDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex());

        byHand.Toggle("Hex_EvalPane");
        var run = await byAgent.CalledAsync("show_decoded_pane", new JsonObject { ["show"] = false });

        run.AssertCalledOnce("show_decoded_pane");
        Assert.IsFalse(ModelOf(byAgent).ShowEvaluatePane);
        Assert.AreEqual(ModelOf(byHand).ShowEvaluatePane, ModelOf(byAgent).ShowEvaluatePane);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Hex/select_range")]
    [AgentCovers("action:Hex/Hex_SelectAll")]
    [CoversNode("hex-ai-act-select-range")]
    public void SelectRange_LeavesThePageAsSelectAllDoes_OverTheWholeFile() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex());

        ModelOf(byHand).SelectAllCommand.Execute(null);
        byHand.Settle();
        await byAgent.CalledAsync("select_range", new JsonObject { ["offset"] = "0", ["length"] = (int)ModelOf(byAgent).Buffer.VirtualLength });

        Assert.AreEqual(ModelOf(byHand).SelectionStart, ModelOf(byAgent).SelectionStart);
        Assert.AreEqual(ModelOf(byHand).SelectionLength, ModelOf(byAgent).SelectionLength);
        Assert.AreEqual(33, ModelOf(byAgent).SelectionLength);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Hex/save_as")]
    [AgentCovers("action:Hex/Hex_SaveMenuSaveAs")]
    [CoversNode("hex-ai-act-save-as")]
    public void SaveAs_WritesTheEditedBytesAsAnotherFile_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var pickers = NSubstitute.Substitute.For<Nexaflow.Session.Services.IFilePickers>();
        NSubstitute.SubstituteExtensions.ReturnsForAnyArgs(
            pickers.PickSaveFileAsync(default, default!, default!, default!, default, default, default),
            call => Task.FromResult<string?>(Path.Combine((string)call[4]!, "by-hand.bin")));
        var (handRuntime, _)  = AgentTest.Windowed(pickers: pickers);
        var (agentRuntime, _) = AgentTest.Windowed();
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy(), handRuntime);
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy(), agentRuntime);
        var write = new JsonObject { ["offset"] = "0", ["bytes"] = "00 11" };
        await byHand.CalledAsync("overwrite_bytes", (JsonObject)write.DeepClone());
        await byAgent.CalledAsync("overwrite_bytes", (JsonObject)write.DeepClone());
        var target = Path.Combine(Path.GetDirectoryName(ModelOf(byAgent).FilePath)!, "by-agent.bin");
        var saveAs = new JsonObject { ["path"] = target };

        await byAgent.CalledAsync("save_as", (JsonObject)saveAs.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(File.Exists(target), "a declined save writes nothing");

        await ModelOf(byHand).SaveAsCommand.ExecuteAsync(null);
        var run = await byAgent.CalledAsync("save_as", saveAs);

        run.AssertCalledOnce("save_as");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual(target, ModelOf(byAgent).FilePath, "the page follows the file");
        Assert.IsFalse(ModelOf(byAgent).IsModified);
        Assert.AreEqual(ModelOf(byHand).IsModified, ModelOf(byAgent).IsModified);
        CollectionAssert.AreEqual(File.ReadAllBytes(ModelOf(byHand).FilePath), File.ReadAllBytes(target), "the two write the same bytes");

        var clean = await byAgent.CalledAsync("save_as", new JsonObject { ["path"] = Path.Combine(Path.GetDirectoryName(target)!, "again.bin") });
        StringAssert.Contains(clean.AnswerToStep(0), "no unsaved edits");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/insert_bytes")]
    [CoversNode("hex-ai-act-insert-bytes")]
    public void InsertBytes_LengthensTheBufferAsTypingInInsertModeDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        var before = File.ReadAllBytes(ModelOf(byAgent).FilePath);
        var insert = new JsonObject { ["offset"] = "0", ["bytes"] = "00 11" };

        await byAgent.CalledAsync("insert_bytes", (JsonObject)insert.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(ModelOf(byAgent).IsModified, "a declined edit is not made");

        var insertMode = byHand.Named<RadioButton>("Hex_EditMode");
        insertMode.Command!.Execute(insertMode.CommandParameter);
        GoToByHand(byHand, "0x0");
        var grid = byHand.Named<Control>("Hex_Bytes");
        foreach (var digit in "0011") grid.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = digit.ToString() });
        byHand.Settle();
        var run = await byAgent.CalledAsync("insert_bytes", insert);

        run.AssertCalledOnce("insert_bytes");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual(before.Length + 2, (int)ModelOf(byAgent).Buffer.VirtualLength, "inserting lengthens the file");
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x11, 0x89 }, Bytes(byAgent, 0, 3), "what was at the offset moves along");
        CollectionAssert.AreEqual(Bytes(byHand, 0, 4), Bytes(byAgent, 0, 4));
        Assert.AreEqual(ModelOf(byHand).Buffer.VirtualLength, ModelOf(byAgent).Buffer.VirtualLength);
        Assert.AreEqual(ModelOf(byHand).IsModified, ModelOf(byAgent).IsModified);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(ModelOf(byAgent).FilePath), "the file is the user's to save");

        await byAgent.CalledAsync("insert_bytes", new JsonObject { ["offset"] = (before.Length + 2).ToString(), ["bytes"] = "FF" });
        Assert.AreEqual(0xFF, Bytes(byAgent, before.Length + 2, 1)[0], "an offset at the end appends");
        var beyond = await byAgent.CalledAsync("insert_bytes", new JsonObject { ["offset"] = "0x1000", ["bytes"] = "FF" });
        StringAssert.Contains(beyond.AnswerToStep(0), "outside the file");

        await byAgent.CalledAsync("save");
        Assert.AreEqual(before.Length + 3, File.ReadAllBytes(ModelOf(byAgent).FilePath).Length, "the saved file has the new length");
    });

    [TestMethod]
    [AgentCovers("tool:Hex/delete_bytes")]
    [CoversNode("hex-ai-act-delete-bytes")]
    public void DeleteBytes_ShortensTheBufferAsTheDeleteKeyDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Hex().OnACopy());
        var before = File.ReadAllBytes(ModelOf(byAgent).FilePath);
        var delete = new JsonObject { ["offset"] = "0", ["length"] = 2 };

        await byAgent.CalledAsync("delete_bytes", (JsonObject)delete.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(ModelOf(byAgent).IsModified, "a declined edit is not made");

        // The grid's Delete key calls DeleteAtCursor; the key is not routed here, the command it runs is.
        ModelOf(byHand).SetModeInsertCommand.Execute(null);
        ModelOf(byHand).SetCursor(0);
        ModelOf(byHand).DeleteAtCursor();
        ModelOf(byHand).DeleteAtCursor();
        byHand.Settle();
        var run = await byAgent.CalledAsync("delete_bytes", delete);

        run.AssertCalledOnce("delete_bytes");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        Assert.AreEqual(before.Length - 2, (int)ModelOf(byAgent).Buffer.VirtualLength, "deleting shortens the file");
        CollectionAssert.AreEqual(Bytes(byHand, 0, 8), Bytes(byAgent, 0, 8));
        Assert.AreEqual(ModelOf(byHand).Buffer.VirtualLength, ModelOf(byAgent).Buffer.VirtualLength);
        Assert.AreEqual(ModelOf(byHand).IsModified, ModelOf(byAgent).IsModified);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(ModelOf(byAgent).FilePath), "the file is the user's to save");

        var beyond = await byAgent.CalledAsync("delete_bytes", new JsonObject { ["offset"] = "30", ["length"] = 10 });
        StringAssert.Contains(beyond.AnswerToStep(0), "outside the file");

        await byAgent.CalledAsync("save");
        CollectionAssert.AreEqual(before.Skip(2).ToArray(), File.ReadAllBytes(ModelOf(byAgent).FilePath), "the saved file is the shorter one");
    });
}
