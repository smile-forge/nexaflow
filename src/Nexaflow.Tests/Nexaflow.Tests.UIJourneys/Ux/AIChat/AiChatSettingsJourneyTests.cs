using System.IO;
using System.Text.Json;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// AI Chat's two settings, by what they govern. With analysis on, closing a conversation has the model sum it up, and the browser shows
/// what it made of it; off, closing one asks the model nothing. With a shorter time to keep conversations, the next time the browser opens
/// an old one is gone from disk, and the ones since stay.
/// </summary>
[TestClass]
[CoversNode("aichat-config")]
public class AiChatSettingsJourneyTests : AssistantJourney
{
    private const string Old = "ux-old-conversation";

    protected override string? LaunchTabKind => "AIChat";

    private string Conversations => Path.Combine(ConfigDir, "Contexts", "Default", "Conversations");

    /// <summary>A conversation two months old: kept for the year the app starts on, and not for a month.</summary>
    protected override void SeedConfig(string configDir)
    {
        base.SeedConfig(configDir);
        var folder = Path.Combine(configDir, "Contexts", "Default", "Conversations", Old);
        Directory.CreateDirectory(folder);
        var then = DateTime.Now.AddDays(-60);
        File.WriteAllText(Path.Combine(folder, "conversation.json"), JsonSerializer.Serialize(new
        {
            Id = Old,
            StartedAt = then,
            Title = "An old conversation",
            Messages = new object[]
            {
                new { Id = "old-1", Text = "an old question", IsUser = true, Timestamp = then },
                new { Id = "old-2", Text = "an old answer", IsUser = false, Timestamp = then },
            },
            Attachments = Array.Empty<string>(),
            Context = Array.Empty<object>(),
        }));
    }

    [TestMethod]
    [JourneyCovers("node:aichat-analysis")]
    [JourneyCovers("node:aichat-config")]
    [JourneyCovers("config:AiChatConfig.IsAnalysisEnabled")]
    [JourneyCovers("config:AiChatConfig.Retention")]
    public void Conversations_are_summed_up_and_kept_as_the_settings_say()
    {
        Assert.IsNotNull(WaitForId("AiChatPage", 20), "The AI Chat page did not load.");
        ChatSays("Where shall we meet", ScriptedReply.Says("By the harbour."));
        ChatSays("When shall we meet", ScriptedReply.Says("At nine."));
        Model.Answer(SumsUp, _ => ScriptedReply.Says("""
            {"topic":"Choosing a meeting place","tone":"Friendly","understandingOfUser":"Likes the sea","summary":"They will meet by the harbour."}
            """));

        RunStep("closed, a conversation is summed up", SummedUp);
        RunStep("with analysis off, it is not", NotSummedUp);
        RunStep("an old conversation goes once they are kept for less long", OldOneGoes);
        AssertJourney();
    }

    private void SummedUp()
    {
        Converse("Where shall we meet?", "By the harbour.");
        Check("Closed, the model is asked what it was about", () => PressNth("CloseTab_Conversation", 0) && WaitForFs(() => Model.Asked.Any(SumsUp), 15));
        Check("having been given what was said", () => Model.Asked.First(SumsUp).LastSaid.Contains("By the harbour.", StringComparison.Ordinal));
        Check("Its summary is in the browser", () => TextShows("They will meet by the harbour.", 10));
        CheckDoes("Its analysis opens", "AiChat_ShowAnalysis", () => WaitForId("AiChat_CloseAnalysis", 5) is not null);
        Check("saying what it was about", () => TextShows("Choosing a meeting place"));
        Check("and what was understood of the user", () => TextShows("Likes the sea"));
        CheckDoes("Its analysis closes", "AiChat_CloseAnalysis", () => WaitForGone("AiChat_CloseAnalysis"));
    }

    private void NotSummedUp()
    {
        InSettings(() => Check("Automatic analysis is turned off", () => SwitchBeside("Automatic Conversation Analysis", false)));
        var before = Model.Asked.Count(SumsUp);
        Converse("When shall we meet?", "At nine.");
        Check("Closed, the model is asked nothing", () =>
            PressNth("CloseTab_Conversation", 0) && WaitForGone("Conversation_Thread") && !WaitForFs(() => Model.Asked.Count(SumsUp) > before, 5));
    }

    private void OldOneGoes()
    {
        Check("The old conversation is still kept", () => Directory.Exists(Path.Combine(Conversations, Old)));
        InSettings(() => Check("Conversations are to be kept a month", () => ChooseSetting("cfg_Retention", "1 Month")));
        Check("The browser closes, and opens again", () =>
            PressNth("CloseTab_AIChat", 0) && WaitForGone("AiChatPage") && OpenPageViaSlash("ai chat", "AiChatPage") is not null);
        Check("The old conversation is gone from disk", () => WaitForFs(() => !Directory.Exists(Path.Combine(Conversations, Old)), 10));
        Check("and the two since are kept", () => Directory.GetDirectories(Conversations).Length == 2);
    }

    /// <summary>A new conversation: one thing said, and its answer on the page.</summary>
    private void Converse(string says, string answer)
    {
        CheckDoes("A new conversation opens", "AiChat_NewConversation", () => WaitForId("Conversation_Thread", 10) is not null);
        Check($"'{says}' is answered there", () =>
            AskTheAiBar(says) && WaitForFs(() => SurfaceText("Conversation_Thread").Contains(answer, StringComparison.Ordinal), 20));
    }

    /// <summary>AI Chat's section of Options, changed and saved.</summary>
    private void InSettings(Action change)
    {
        var list = OpenOptions("AiChatPage");
        SelectSection(list, "AI Chat", "cfg_Retention");
        change();
        CheckDoes("Save keeps it and closes Options", "Options_Save", () => WaitForGone("Chrome_OptionsPanel", 5));
    }

    private static bool SumsUp(ModelRequest request) => request.System.Contains("You analyze a conversation", StringComparison.Ordinal);
}
