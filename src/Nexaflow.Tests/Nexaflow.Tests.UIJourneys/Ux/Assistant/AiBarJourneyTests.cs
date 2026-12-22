using System.IO;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The AI bar, over a folder of files: what is typed is asked with the page's context or without it; while the model answers the bar says
/// so and offers Cancel and Queue; the answer comes back on the bar's line, the whole of it in the reply card, and what is asked next goes
/// on from it. What the assistant would change it asks for first — denied, nothing changes — and a plan agreed to runs without asking
/// again. It can fill the box in instead, and leave slow work running that is listed, stopped or finished. Last, the bar's conversation
/// carries on as a page.
/// </summary>
[TestClass]
[CoversNode("aibar-bar-reply")]
public partial class AiBarJourneyTests : AssistantJourney
{
    private string _folder = "";

    [TestMethod]
    [JourneyCovers("node:chrome-aibar")]
    [JourneyCovers("node:aibar-input-group")]
    [JourneyCovers("node:aibar-bar-reply")]
    [JourneyCovers("node:aibar-response-overlay")]
    [JourneyCovers("node:aibar-cancel")]
    [JourneyCovers("node:aibar-queue")]
    [JourneyCovers("node:aibar-prefill")]
    [JourneyCovers("node:aibar-background-tasks")]
    [JourneyCovers("node:aibar-activity-ticker")]
    [JourneyCovers("node:chrome-activity-ticker")]
    [JourneyCovers("node:ai-intent-symbol")]
    [JourneyCovers("node:aibar-chat-key-hooks")]
    public void The_bar_asks_answers_waits_for_a_yes_and_leaves_work_running()
    {
        _folder = TestTemp.CreateSubdirectory("ux-aibar-").FullName;
        File.WriteAllText(Path.Combine(_folder, "notes.md"), "# Harbour\n\nThe ferry leaves at nine.\n\n# Market\n\nIt opens on Saturdays.\n");
        File.WriteAllText(Path.Combine(_folder, "draft.txt"), "a list of ferries");
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "Default FileSystem tab did not load.");
        NavigateFileBrowserTo(_folder);

        RunStep("the box takes lines, clears, and is reached from anywhere", TheBox);
        RunStep("a question is answered on the line, in full in the card, and goes on from there", AnsweredInTheBar);
        RunStep("the page goes with the question, or stays behind", WithThePageOrWithout);
        RunStep("Cancel gives the words back", Cancelled);
        RunStep("words queued while it answers reach it", Queued);
        RunStep("a change is asked for first", AskedFirst);
        RunStep("a plan agreed to runs without asking again", Planned);
        RunStep("it fills the box in for the user to send", FilledIn);
        RunStep("slow work is left running, listed, and stopped", LeftRunning);
        RunStep("slow work left alone is finished", LeftToFinish);
        RunStep("over a console, a line goes to whoever it is meant for", OverAConsole);
        RunStep("the bar's conversation carries on as a page", CarriedOn);
        AssertJourney();
    }

    private void TheBox()
    {
        Check("Ctrl+Tab brings the keyboard to it from the file browser", () =>
        {
            // The window may have opened with the keyboard in the box already: F6 takes it to the page.
            if (!InFront()) return false;
            if (FocusIsIn("AiInputBox")) Keyboard.Type(VirtualKeyShort.F6);
            return WaitForFs(() => !FocusIsIn("AiInputBox"), 3) && ToTheAiBar();
        });
        Check("Shift+Enter starts another line rather than sending", () =>
        {
            if (!InFront()) return false;
            Keyboard.Type("one");
            Keyboard.TypeSimultaneously(VirtualKeyShort.SHIFT, VirtualKeyShort.RETURN);
            Keyboard.Type("two");
            return WaitForFs(() => Box().ReplaceLineEndings("\n") == "one\ntwo", 3) && ChatAsked.Count == 0;
        });
        Check("The dot says the assistant is listening", () => WaitForFs(() => Status() == "Listening…", 3));
        Check("Clear empties it", () => ClearBox());
    }

    private void AnsweredInTheBar()
    {
        var answering = new TaskCompletionSource();
        ChatSays("capital of France", ScriptedReply.Says("Paris. It stands on the Seine, and is the country's largest city.") with { HeldBy = answering.Task });
        ChatSays("And of Spain", ScriptedReply.Says("Madrid."));
        ChatSays("once more", ScriptedReply.Says("Lisbon."));

        Check("A question is typed and sent", () => AskTheAiBar("What is the capital of France?"));
        Check("While it answers, the dot says it is busy", () => WaitForFs(() => Status() == "AI busy…", 10));
        Check("Queue takes the page switch's place", () => WaitForId("AiBar_Queue", 3) is not null && WaitForGone("AiBar_ContextToggle", 2));
        Check("The ticker says which model is at work", () => TextShows($"⟳ OpenAI ({Chat})", 10));

        answering.SetResult();
        Check("The answer comes back on the line", () => BarComesToSay("Paris."));
        Check("The ticker says nothing is running", () => TextShows("✓ Idle", 10));
        Check("The page switch is back", () => WaitForId("AiBar_ContextToggle", 3) is not null && WaitForGone("AiBar_Queue", 2));

        CheckDoes("A click on the line opens the whole of it", "AiBar_Reply", () => WaitForId("AiCard_Close", 5) is not null);
        Check("as the model wrote it", () => WaitForFs(() => SurfaceText(MainWindow).Contains("the country's largest city", StringComparison.Ordinal), 5));
        Check("over a page that can still be used", () => WaitForId("DirectoryTree", 2)?.IsEnabled == true);
        CheckDoes("Close puts the card away and leaves the line", "AiCard_Close", () => WaitForGone("AiCard_Close") && BarSays().StartsWith("Paris.", StringComparison.Ordinal));

        Check("What is asked next is answered too", () => AskTheAiBar("And of Spain?") && BarComesToSay("Madrid."));
        Check("as part of the same conversation", () => ChatAsked[^1].Messages.Any(message => message.Role == "assistant" && message.Text.StartsWith("Paris.", StringComparison.Ordinal)));

        CheckDoes("Dismiss puts the answer away", "AiBar_ReplyDismiss", () => WaitForGone("AiBar_Reply"));
        Check("and ends the conversation: the next question starts another", () =>
            AskTheAiBar("Tell me once more") && BarComesToSay("Lisbon.") && !ChatAsked[^1].Messages.Any(message => message.Role == "assistant"));
        PutAnswerAway();
    }

    private void WithThePageOrWithout()
    {
        ChatSays("what is here", ScriptedReply.Says("Two files."));

        Check("Asked with the page, the model reads what the page holds", () =>
            SetToggle("AiBar_ContextToggle", true) && AskTheAiBar("Tell me what is here") && BarComesToSay("Two files.")
            && ChatAsked[^1].System.Contains(Path.GetFileName(_folder), StringComparison.OrdinalIgnoreCase));
        PutAnswerAway();
        Check("Asked without it, the model does not", () =>
            SetToggle("AiBar_ContextToggle", false) && AskTheAiBar("Tell me what is here") && BarComesToSay("Two files.")
            && !ChatAsked[^1].System.Contains(Path.GetFileName(_folder), StringComparison.OrdinalIgnoreCase));
        PutAnswerAway();
        Check("The page goes with the next again", () => SetToggle("AiBar_ContextToggle", true));
    }

    private void Cancelled()
    {
        var never = new TaskCompletionSource();
        ChatSays("long story", ScriptedReply.Says("Once upon a time.") with { HeldBy = never.Task });

        Check("A question that takes a while is sent", () => AskTheAiBar("Tell me a long story") && WaitForFs(() => Status() == "AI busy…", 10));
        CheckDoes("Cancel stops it, and the words are back in the box", "AiBar_Send", () => WaitForFs(() => Box() == "Tell me a long story", 10));
        Check("Nothing is left of the answer", () => WaitForGone("AiBar_Queue") && WaitForGone("AiBar_Reply"));
        never.SetResult();
        Check("nor comes after", () => !WaitForFs(() => BarSays().Length > 0, 2));
        Check("The box clears", () => ClearBox());
    }

    private void Queued()
    {
        var answering = new TaskCompletionSource();
        ChatSays("Count the files", ScriptedReply.Says("Two files.") with { HeldBy = answering.Task });
        ChatSays("Only the markdown", ScriptedReply.Says("One markdown file."));

        Check("A question is sent", () => AskTheAiBar("Count the files") && WaitForId("AiBar_Queue", 10) is not null);
        Check("More can be typed while it answers", () => TypeInTheBox("Only the markdown ones"));
        CheckDoes("Queue takes it", "AiBar_Queue", () => WaitForFs(() => Box().Length == 0, 5));
        answering.SetResult();
        Check("The answer takes it into account", () => BarComesToSay("One markdown file."));
        Check("in the run already under way", () => ChatAsked[^1].Messages.Any(message => message.Text.Contains("Count the files", StringComparison.Ordinal)));
        PutAnswerAway();
    }

    private void AskedFirst()
    {
        string draft = Path.Combine(_folder, "draft.txt"), renamed = Path.Combine(_folder, "ferries.txt");
        ChatSays("Rename the draft", Renaming("draft.txt", "ferries.txt", "The new name says what it holds."));
        AnswerTool("Renamed", "It is ferries.txt now.");
        AnswerTool("user chose not to", "Left as it was.");

        Check("A request to change a file is sent", () => AskTheAiBar("Rename the draft"));
        Check("It is put to the user before anything is done", () => WaitForId("AiBar_Allow", 20) is not null && File.Exists(draft));
        CheckDoes("Its line opens what it says of it", "AiBar_Reply", () =>
            WaitForFs(() => SurfaceText(MainWindow).Contains("The new name says what it holds.", StringComparison.Ordinal), 5));
        CheckDoes("Denied, nothing is changed", "AiBar_Deny", () => BarComesToSay("Left as it was.") && File.Exists(draft) && !File.Exists(renamed));
        PutAnswerAway();

        Check("Asked again, it asks again", () => AskTheAiBar("Rename the draft") && WaitForId("AiBar_Allow", 20) is not null);
        CheckDoes("Allowed, the file is renamed", "AiBar_Allow", () => WaitForFs(() => File.Exists(renamed) && !File.Exists(draft), 10));
        Check("and the answer says so", () => BarComesToSay("It is ferries.txt now."));
        PutAnswerAway();
    }

    private void Planned()
    {
        string before = Path.Combine(_folder, "plan-before.txt"), after = Path.Combine(_folder, "plan-after.txt");
        File.WriteAllText(before, "to be moved");
        ChatSays("Tidy this folder", ScriptedReply.Calling("propose_plan", new JsonObject
        {
            ["title"] = "Tidy the names",
            ["steps"] = new JsonArray(new JsonObject { ["title"] = "Give the plan's file its new name", ["tool"] = "rename_file" }),
        }));
        AnswerTool("Renamed", "All tidy.");
        Model.Answer(request => request.Model == Chat && request.LastRole == "tool" && request.LastSaid.Contains("plan is approved", StringComparison.Ordinal),
                     _ => Renaming("plan-before.txt", "plan-after.txt"));

        Check("A bigger request is answered with a plan", () => AskTheAiBar("Tidy this folder") && WaitForId("AiBar_Allow", 20) is not null);
        Check("named on the line", () => BarComesToSay("Tidy the names", 5));
        CheckDoes("Its line opens the steps", "AiBar_Reply", () =>
            WaitForFs(() => SurfaceText(MainWindow).Contains("Give the plan's file its new name", StringComparison.Ordinal), 5));
        CheckDoes("Agreed to, its steps run without asking again", "AiBar_Allow", () => BarComesToSay("All tidy.") && File.Exists(after) && !File.Exists(before));
        PutAnswerAway();
    }

    private void FilledIn()
    {
        // Held until the bar is seen to have sent the question: a suggestion at once would fill the box before it was seen empty.
        var suggesting = new TaskCompletionSource();
        ChatSays("What could I ask", ScriptedReply.Calling("suggest_input", new JsonObject { ["text"] = "Count the words in notes.md" }) with { HeldBy = suggesting.Task });

        Check("A question about what to ask is sent", () => AskTheAiBar("What could I ask?"));
        suggesting.SetResult();
        Check("The box is filled in", () => WaitForFs(() => Box() == "Count the words in notes.md", 20));
        var asked = ChatAsked.Count;
        Check("and nothing is sent until the user sends it", () => !WaitForFs(() => ChatAsked.Count > asked || BarSays().Length > 0, 2));
        Check("The box clears", ClearBox);
    }

    private void LeftRunning()
    {
        var working = new TaskCompletionSource();
        SummariseWith(ScriptedReply.Says("A harbour and its market.") with { HeldBy = working.Task });

        Check("Slow work is asked for and allowed", () => AskTheAiBar("Summarise the notes") && WaitForId("AiBar_Allow", 20) is not null && PressNth("AiBar_Allow", 0));
        Check("The answer does not wait for it", () => BarComesToSay("I'll leave that running."));
        Check("The pill counts it", () => WaitForFs(() => WaitForId("AiBar_BackgroundTasks", 1)?.Name == "1 background task", 10));
        CheckDoes("The pill lists it, with Stop", "AiBar_BackgroundTasks", () => WaitForId("AiBar_BackgroundTaskStop", 5) is not null);
        CheckDoes("Stop ends it, and the pill goes", "AiBar_BackgroundTaskStop", () => WaitForGone("AiBar_BackgroundTasks", 10));
        working.SetResult();
        Check("Nothing is made of it", () => WaitForId("TabItem_Writing", 3) is null);
        PutAnswerAway();
    }

    private void LeftToFinish()
    {
        SummariseWith(ScriptedReply.Says("A harbour and its market."));

        Check("The same work is asked for and allowed", () => AskTheAiBar("Summarise the notes") && WaitForId("AiBar_Allow", 20) is not null && PressNth("AiBar_Allow", 0));
        Check("Left alone, it opens the summary as a document of its own", () => WaitForId("TabItem_Writing", 30) is { } made && made.Name.StartsWith("notes (summary", StringComparison.Ordinal));
        Check("of what the model said of each part", () => WaitForFs(() => SurfaceText(MainWindow).Split("A harbour and its market.").Length > 2, 10));
        Check("and is no longer counted", () => WaitForGone("AiBar_BackgroundTasks", 10));
        PutAnswerAway();
    }

    private void CarriedOn()
    {
        ChatSays("capital of Norway", ScriptedReply.Says("Oslo."));
        ChatSays("how many live there", ScriptedReply.Says("About seven hundred thousand."));

        Check("A question is answered in the bar", () => AskTheAiBar("What is the capital of Norway?") && BarComesToSay("Oslo."));
        CheckDoes("Continue as Conversation opens it as a page", "AiBar_ContinueAsConversation", () => WaitForId("Conversation_Thread", 10) is not null && WaitForGone("AiBar_Reply"));
        Check("holding what was said", () => WaitForFs(() => SurfaceText("Conversation_Thread").Contains("Oslo.", StringComparison.Ordinal), 5));
        Check("What is typed now is answered there", () => AskTheAiBar("And how many live there?")
            && WaitForFs(() => SurfaceText("Conversation_Thread").Contains("About seven hundred thousand.", StringComparison.Ordinal), 20));
        Check("knowing what went before", () => ChatAsked.Last(request => request.LastSaid.Contains("how many live there", StringComparison.Ordinal))
                                                        .Messages.Any(message => message.Text.Contains("Oslo.", StringComparison.Ordinal)));
    }

    // ── What the model is made to do ─────────────────────────────────────────

    private static ScriptedReply Renaming(string name, string to, string saying = "")
        => ScriptedReply.Calling("rename_file", new JsonObject { ["name"] = name, ["new_name"] = to }, saying);

    /// <summary>What the model says once a tool has answered it with words holding <paramref name="outcome"/>.</summary>
    private void AnswerTool(string outcome, string says)
        => Model.Answer(request => request.Model == Chat && request.LastRole == "tool" && request.LastSaid.Contains(outcome, StringComparison.OrdinalIgnoreCase),
                        _ => ScriptedReply.Says(says));

    /// <summary>The notes are summarised in the background: what they are is said as the work asks for it, and every part of them is
    /// summarised as <paramref name="part"/>.</summary>
    private void SummariseWith(ScriptedReply part)
    {
        Model.Answer(request => request.Model == Chat && request.Tools.Count == 0, _ => part);
        Model.Answer(request => request.Model == Chat && request.System.Contains("You say what a whole document is", StringComparison.Ordinal), _ => part with
        {
            Text = "GENRE: non-fiction\nTOPIC: a harbour town\nAUDIENCE: visitors\nINTENT: to inform\nREGISTER: neutral\nTONE: plain\nVOICE: impersonal, present\n"
                 + "STYLE: short sentences\nLANGUAGE: English",
        });
        ChatSays("Summarise the notes", ScriptedReply.Calling("summarize_document", new JsonObject { ["document"] = Path.Combine(_folder, "notes.md") }));
        AnswerTool("background", "I'll leave that running.");
    }

    // ── The box ──────────────────────────────────────────────────────────────

    private string Box() => WaitForId("AiInputBox", 2)?.AsTextBox().Text ?? "";

    private bool TypeInTheBox(string text)
    {
        if (WaitForId("AiInputBox", 5) is not { IsEnabled: true } box) return false;
        box.Click();
        if (!InFront()) return false;
        Keyboard.Type(text);
        return WaitForFs(() => Box() == text, 3);
    }

    /// <summary>Clear shows while the pointer is over the box, so it is pressed from there.</summary>
    private bool ClearBox()
    {
        if (WaitForId("AiInputBox", 5) is not { } box) return false;
        Mouse.MoveTo(CentreOf(box));
        return PressNth("AiBar_Clear", 0) && WaitForFs(() => Box().Length == 0, 3);
    }

    /// <summary>The answer, where one is up, put away: each step asks as if for the first time.</summary>
    private void PutAnswerAway()
    {
        if (WaitForId("AiBar_ReplyDismiss", 1) is null) return;
        PressNth("AiBar_ReplyDismiss", 0);
        WaitForGone("AiBar_Reply");
    }
}
