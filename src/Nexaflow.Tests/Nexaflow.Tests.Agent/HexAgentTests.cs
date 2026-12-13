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
}
