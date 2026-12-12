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
}
