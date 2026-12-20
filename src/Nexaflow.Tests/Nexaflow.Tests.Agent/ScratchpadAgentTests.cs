using System.Text.Json.Nodes;

using Nexaflow.Features.Scratchpad.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Scratchpad: what the model is told of the board, that each tool reads or changes the board as it says, and that a note
/// the model adds is on the board as a note the user adds is. The board is kept between runs, so each test writes notes of its own, each
/// with a word of its own, and asks about those.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("scratchpad-ai-act")]
public class ScratchpadAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Scratchpad(), body);

    private static ScratchpadViewModel ModelOf(OpenedPage page) => (ScratchpadViewModel)page.ViewModel;

    /// <summary>A word no other test's note holds.</summary>
    private static string Word(string stem) => $"{stem}{Guid.NewGuid():N}"[..16];

    /// <summary>A note the user puts on the board, as a paste does, saying <paramref name="content"/>.</summary>
    private static PostItViewModel Pasted(OpenedPage page, string content) => ModelOf(page).AddNoteWithContent(content, new(40, 40));

    [TestMethod]
    [AgentCovers("context:Scratchpad")]
    [CoversNode("scratchpad-ai-context")]
    public void TheModelIsToldHowManyNotesAreOnTheBoard_AndOfWhichColours() => OnUi(async page =>
    {
        Pasted(page, Word("alpha"));
        Pasted(page, Word("beta"));
        var vm = ModelOf(page);

        var asked = await page.AskAsync("What is on the board?", ModelPlays.Answering("Some notes."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $"Scratchpad: {vm.Notes.Count} note(s)");
        foreach (var colour in vm.Notes.Select(note => note.Color).Distinct())
            StringAssert.Contains(told, $" {colour}", "each colour on the board, with how many notes are of it");
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_list_notes")]
    [CoversNode("scratchpad-ai-act-scratchpad-list-notes")]
    public void ListNotes_TellsTheModelWhatIsOnTheBoard_AndNarrowsToAColour() => OnUi(async page =>
    {
        var word = Word("lister");
        var note = Pasted(page, $"# {word}\nbody");

        var all = await page.CalledAsync("scratchpad_list_notes");
        all.AssertCalledOnce("scratchpad_list_notes");
        StringAssert.Contains(all.AnswerToStep(0), $"{ModelOf(page).Notes.Count} note(s):");
        StringAssert.Contains(all.AnswerToStep(0), word, "the first line of the note, as its preview");

        var none = await page.CalledAsync("scratchpad_list_notes", new JsonObject { ["color"] = "Chartreuse" });
        StringAssert.Contains(none.AnswerToStep(0), "No notes match colour 'Chartreuse'.");
        Assert.IsTrue(ModelOf(page).Notes.Contains(note), "asking changes nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_read_notes")]
    [CoversNode("scratchpad-ai-act-scratchpad-read-notes")]
    public void ReadNotes_GivesTheModelANotesWholeText_ByItsId() => OnUi(async page =>
    {
        var word = Word("reader");
        var note = Pasted(page, $"# {word}\nthe second line");
        var id   = ModelOf(page).SnapshotNotes().First(snapshot => snapshot.Content.Contains(word)).Id;

        var run = await page.CalledAsync("scratchpad_read_notes", new JsonObject { ["id"] = id });

        run.AssertCalledOnce("scratchpad_read_notes");
        StringAssert.Contains(run.AnswerToStep(0), "the second line", "not only its first line");
        Assert.AreEqual(1, run.AnswerToStep(0).Split("── [").Length - 1, "only the note asked for");
        Assert.IsTrue(ModelOf(page).Notes.Contains(note));
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_add_note")]
    [CoversNode("scratchpad-ai-act-scratchpad-add-note")]
    public void AddNote_PutsANoteOnTheBoard_WhichTheModelIsThenToldOf() => OnUi(async page =>
    {
        var word  = Word("added");
        var vm    = ModelOf(page);
        var count = vm.Notes.Count;

        var run = await page.CalledAsync("scratchpad_add_note", new JsonObject { ["content"] = $"# {word}" });

        run.AssertCalledOnce("scratchpad_add_note");
        Assert.AreEqual(count + 1, vm.Notes.Count, "one note more on the board");
        Assert.IsTrue(vm.SnapshotNotes().Any(snapshot => snapshot.Content.Contains(word)), "saying what the model wrote");
        StringAssert.Contains(run.AnswerToStep(0), "Created note [");
        StringAssert.Contains(page.Context, $"Scratchpad: {count + 1} note(s)", "and the model is told so from then on");

        var refused = await page.CalledAsync("scratchpad_add_note", new JsonObject { ["content"] = "  " });
        StringAssert.Contains(refused.AnswerToStep(0), "A note needs some content.");
        Assert.AreEqual(count + 1, vm.Notes.Count, "a note with nothing in it is not put on the board");
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/search_page")]
    [CoversNode("scratchpad-ai-act")]
    public void SearchPage_GivesTheModelTheNotesThatHoldAWord_AndLeavesWhatTheUserSeesAlone() => OnUi(async page =>
    {
        var word = Word("needle");
        Pasted(page, $"a note about {word}");

        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = word });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), word);
        Assert.IsFalse(ModelOf(page).HasSearchMatches, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/show_search_results")]
    [CoversNode("scratchpad-ai-act")]
    public void ShowSearchResults_MarksTheNotesTheModelKept_OnTheBoard() => OnUi(async page =>
    {
        var word = Word("kept");
        Pasted(page, $"a note about {word}");
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", $$"""{"query":"{{word}}"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{System.Text.RegularExpressions.Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the note.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.IsTrue(ModelOf(page).HasSearchMatches, "what the model kept is what the user is now shown");
    });

    [TestMethod]
    [AgentCovers("action:Scratchpad/Scratchpad_AddNote")]
    [CoversNode("scratchpad-ai-act-scratchpad-add-note")]
    public void AddingANote_PutsOneOnTheBoard_AsTheAddNoteButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Scratchpad());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Scratchpad());
        var before = (Hand: ModelOf(byHand).Notes.Count, Agent: ModelOf(byAgent).Notes.Count);

        byHand.Press("Scratchpad_AddNote");
        await byAgent.CalledAsync("scratchpad_add_note", new JsonObject { ["content"] = "from the model" });

        Assert.AreEqual(before.Hand + 1, ModelOf(byHand).Notes.Count, "the button puts one note on the board");
        Assert.AreEqual(before.Agent + 1, ModelOf(byAgent).Notes.Count, "so does the tool");
        StringAssert.Contains(byHand.Context, $"Scratchpad: {ModelOf(byHand).Notes.Count} note(s)");
        StringAssert.Contains(byAgent.Context, $"Scratchpad: {ModelOf(byAgent).Notes.Count} note(s)", "and each is told so");
    });

    /// <summary>The id the tools name a note by.</summary>
    private static string IdOf(PostItViewModel note) => note.Note.Id.ToString("N")[..8];

    /// <summary>Two pages on the board, each with a note of its own, so that what one does to its note is not seen by the other.</summary>
    private static async Task<(OpenedPage Hand, PostItViewModel HandNote, OpenedPage Agent, PostItViewModel AgentNote)> TwoBoardsAsync(
        Nexaflow.Session.Models.WorkspaceRuntime? handRuntime = null, Nexaflow.Session.Models.WorkspaceRuntime? agentRuntime = null)
    {
        var byHand  = await OpenedPage.OpenAsync(PageSamples.Scratchpad(), handRuntime);
        var byAgent = await OpenedPage.OpenAsync(PageSamples.Scratchpad(), agentRuntime);
        return (byHand, Pasted(byHand, Word("hand")), byAgent, Pasted(byAgent, Word("agent")));
    }

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_style_note")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorBlue")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorGreen")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorOrange")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorPink")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorPurple")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorWhite")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteColorYellow")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteShapeBubble")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteShapeDiagonals")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteShapeRounded")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteShapeSquare")]
    [AgentCovers("action:Scratchpad/Scratchpad_NotePin")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteFront")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteBack")]
    [CoversNode("scratchpad-ai-act-style-note")]
    public void StyleNote_LeavesANoteAsTheHeadersRibbonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, handNote, byAgent, agentNote) = await TwoBoardsAsync();
        using var _ = byHand;
        using var __ = byAgent;

        foreach (var color in new[] { "Blue", "Green", "Orange", "Pink", "Purple", "White", "Yellow" })
        {
            handNote.ChangeColorCommand.Execute(color);
            var run = await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = IdOf(agentNote), ["color"] = color.ToLowerInvariant() });
            run.AssertCalledOnce("scratchpad_style_note");
            Assert.AreEqual(0, run.Approver.BatchRequests, "restyling a note runs without asking");
            Assert.AreEqual(handNote.Color, agentNote.Color, color);
        }

        foreach (var shape in new[] { "Square", "Rounded", "DiagonalsRounded", "SpeechBubble" })
        {
            handNote.ChangeShapeCommand.Execute(shape);
            await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = IdOf(agentNote), ["shape"] = shape });
            Assert.AreEqual(handNote.Shape, agentNote.Shape, shape);
        }

        var wasPinned = handNote.IsPinned;
        handNote.TogglePinCommand.Execute(null);
        await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = IdOf(agentNote), ["pinned"] = !wasPinned });
        Assert.AreEqual(!wasPinned, agentNote.IsPinned);
        Assert.AreEqual(handNote.IsPinned, agentNote.IsPinned);

        handNote.SendToBackCommand.Execute(null);
        await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = IdOf(agentNote), ["layer"] = "back" });
        Assert.AreEqual(0, agentNote.ZIndex);
        Assert.AreEqual(handNote.ZIndex, agentNote.ZIndex);

        handNote.BringToFrontCommand.Execute(null);
        await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = IdOf(agentNote), ["layer"] = "front" });
        Assert.AreEqual(ModelOf(byAgent).Notes.Max(note => note.ZIndex), agentNote.ZIndex, "in front of every other note");

        var unknown = await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = IdOf(agentNote), ["color"] = "chartreuse" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown colour 'chartreuse'");
        var nobody = await byAgent.CalledAsync("scratchpad_style_note", new JsonObject { ["id"] = "zzzzzzzz", ["color"] = "Blue" });
        StringAssert.Contains(nobody.AnswerToStep(0), "No note on the board has the id");
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_remove_note")]
    [AgentCovers("action:Scratchpad/Scratchpad_NoteRemove")]
    [CoversNode("scratchpad-ai-act-remove-note")]
    public void RemoveNote_SendsANoteToTheBinAsItsCloseButtonDoes_OnlyOnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, handNote, byAgent, agentNote) = await TwoBoardsAsync();
        using var _ = byHand;
        using var __ = byAgent;

        handNote.RemoveCommand.Execute(null);
        await byAgent.CalledAsync("scratchpad_remove_note", new JsonObject { ["id"] = IdOf(agentNote) }, approver: new RecordingApprover { BatchResult = false });
        Assert.IsTrue(ModelOf(byAgent).Notes.Contains(agentNote), "a declined removal leaves the note where it is");

        var run = await byAgent.CalledAsync("scratchpad_remove_note", new JsonObject { ["id"] = IdOf(agentNote) });

        run.AssertCalledOnce("scratchpad_remove_note");
        Assert.AreEqual(1, run.Approver.BatchRequests, "a note leaving the board is put to the user first");
        Assert.IsFalse(ModelOf(byAgent).Notes.Contains(agentNote));
        Assert.IsFalse(ModelOf(byHand).Notes.Contains(handNote));
        Assert.IsTrue(ModelOf(byAgent).RecycleBinSnapshot().Any(note => note.Id == IdOf(agentNote)), "it is in the bin, not gone");
        Assert.IsTrue(ModelOf(byHand).RecycleBinSnapshot().Any(note => note.Id == IdOf(handNote)));
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_list_recycle_bin")]
    [AgentCovers("tool:Scratchpad/scratchpad_restore_note")]
    [AgentCovers("tool:Scratchpad/scratchpad_delete_from_bin")]
    [AgentCovers("tool:Scratchpad/scratchpad_show_recycle_bin")]
    [AgentCovers("action:Scratchpad/Scratchpad_RecycleBin")]
    [AgentCovers("action:Scratchpad/Scratchpad_BinRestore")]
    [AgentCovers("action:Scratchpad/Scratchpad_BinDelete")]
    [CoversNode("scratchpad-ai-act-list-recycle-bin")]
    [CoversNode("scratchpad-ai-act-restore-note")]
    [CoversNode("scratchpad-ai-act-delete-from-bin")]
    [CoversNode("scratchpad-ai-act-show-recycle-bin")]
    public void TheRecycleBin_IsListedShownRestoredAndDeletedFrom_AsItsButtonsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, handNote, byAgent, agentNote) = await TwoBoardsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (ModelOf(byHand), ModelOf(byAgent));
        var keeper = Pasted(byAgent, Word("keeper"));
        handNote.RemoveCommand.Execute(null);
        agentNote.RemoveCommand.Execute(null);
        keeper.RemoveCommand.Execute(null);

        var listed = await byAgent.CalledAsync("scratchpad_list_recycle_bin");
        listed.AssertCalledOnce("scratchpad_list_recycle_bin");
        StringAssert.Contains(listed.AnswerToStep(0), $"[{IdOf(agentNote)}]");
        StringAssert.Contains(listed.AnswerToStep(0), $"[{IdOf(keeper)}]");

        byHand.Press("Scratchpad_RecycleBin");
        await byAgent.CalledAsync("scratchpad_show_recycle_bin", new JsonObject { ["show"] = true });
        Assert.IsTrue(agent.ShowingRecycleBin);
        Assert.AreEqual(hand.ShowingRecycleBin, agent.ShowingRecycleBin);
        StringAssert.Contains(byAgent.Context, "The recycle bin is showing.");
        await byAgent.CalledAsync("scratchpad_show_recycle_bin", new JsonObject { ["show"] = false });
        Assert.IsFalse(agent.ShowingRecycleBin);

        hand.RestoreNoteCommand.Execute(hand.RecycleBinNotes.First(note => IdOf(note) == IdOf(handNote)));
        var restored = await byAgent.CalledAsync("scratchpad_restore_note", new JsonObject { ["id"] = IdOf(agentNote) });
        restored.AssertCalledOnce("scratchpad_restore_note");
        Assert.AreEqual(0, restored.Approver.BatchRequests, "a note coming back asks nothing");
        Assert.AreEqual(hand.Notes.Any(note => IdOf(note) == IdOf(handNote)), agent.Notes.Any(note => IdOf(note) == IdOf(agentNote)));
        Assert.IsTrue(agent.Notes.Any(note => IdOf(note) == IdOf(agentNote)), "back on the board");
        Assert.IsFalse(agent.RecycleBinSnapshot().Any(note => note.Id == IdOf(agentNote)), "and out of the bin");

        await byAgent.CalledAsync("scratchpad_delete_from_bin", new JsonObject { ["id"] = IdOf(keeper) }, approver: new RecordingApprover { BatchResult = false });
        Assert.IsTrue(agent.RecycleBinSnapshot().Any(note => note.Id == IdOf(keeper)), "a declined deletion leaves the note in the bin");

        var deleted = await byAgent.CalledAsync("scratchpad_delete_from_bin", new JsonObject { ["id"] = IdOf(keeper) });
        deleted.AssertCalledOnce("scratchpad_delete_from_bin");
        Assert.AreEqual(1, deleted.Approver.BatchRequests, "deleting for good is put to the user first");
        Assert.IsFalse(agent.RecycleBinSnapshot().Any(note => note.Id == IdOf(keeper)));
        var nobody = await byAgent.CalledAsync("scratchpad_restore_note", new JsonObject { ["id"] = IdOf(keeper) });
        StringAssert.Contains(nobody.AnswerToStep(0), "No note in the recycle bin has the id");
    });

    [TestMethod]
    [AgentCovers("tool:Scratchpad/scratchpad_empty_recycle_bin")]
    [AgentCovers("action:Scratchpad/Scratchpad_BinOptions")]
    [CoversNode("scratchpad-ai-act-empty-recycle-bin")]
    public void EmptyRecycleBin_DeletesWhatIsInTheBinAsItsMenuItemDoes_OnlyOnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (handRuntime, handWindow) = AgentTest.Windowed();
        var (agentRuntime, _) = AgentTest.Windowed();
        handWindow.Answers = true;
        var (byHand, handNote, byAgent, agentNote) = await TwoBoardsAsync(handRuntime, agentRuntime);
        using var _ = byHand;
        using var __ = byAgent;
        handNote.RemoveCommand.Execute(null);
        agentNote.RemoveCommand.Execute(null);

        await byAgent.CalledAsync("scratchpad_empty_recycle_bin", approver: new RecordingApprover { BatchResult = false });
        Assert.IsTrue(ModelOf(byAgent).RecycleBinSnapshot().Count > 0, "a declined emptying leaves the bin as it was");

        var run = await byAgent.CalledAsync("scratchpad_empty_recycle_bin");

        run.AssertCalledOnce("scratchpad_empty_recycle_bin");
        Assert.AreEqual(1, run.Approver.BatchRequests, "deleting for good is put to the user first");
        Assert.AreEqual(0, ModelOf(byAgent).RecycleBinSnapshot().Count);

        // The bin is the workspace's, shared by both pages: the menu item empties it as the tool did.
        Pasted(byHand, Word("again")).RemoveCommand.Execute(null);
        Assert.IsTrue(ModelOf(byHand).RecycleBinSnapshot().Count > 0);
        ModelOf(byHand).EmptyRecycleBinCommand.Execute(null);
        Assert.AreEqual(0, ModelOf(byHand).RecycleBinSnapshot().Count);
        Assert.AreEqual(0, ModelOf(byAgent).RecycleBinSnapshot().Count);
    });
}
