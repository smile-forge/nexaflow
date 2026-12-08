using System;
using System.IO;
using System.Text.Json;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.AIChat.UI;

/// <summary>
/// One-pass UI journey for the AI chat browser and the conversation view behind it: seeds a transcript with one attached file,
/// exercises the browser row's controls and the analysis overlay, opens the conversation, pins a tab to it through the add-context
/// menu, opens and closes that chip's preview, unpins it, removes the attachment, and works the banner's disclosure — soft-asserting
/// each so a single gap does not hide the rest. The pages ship with the Avalonia app, so it runs with NEXAFLOW_TEST_JOURNEY_APP=Shell.
/// <para>
/// It also stands in for the check the ViewModel tests cannot give: that the views really load and bind (the user-bubble timestamp
/// and rewind template, the context banner, the chips and the preview panel). A wrong resource key or a mistyped binding path draws
/// nothing rather than throwing, and the base class turns any UI-thread exception into a failure here.
/// </para>
/// <para>
/// Two controls are present-checked rather than pressed, both because they destroy the fixture the rest of the journey needs. Delete
/// removes the conversation's folder from disk, including the transcript seeded below. Rewind writes the truncated transcript back
/// over conversation.json, and its own doc comment says the dropped turns are gone for good.
/// </para>
/// <para>
/// The conversation tab is deliberately never closed. Closing it runs <c>OnOwnerClosed</c>, which queues a
/// <c>ConversationAnalysisTask</c> for any conversation with messages — and this one has four. No provider is configured in a
/// journey's throwaway config dir so nothing would be sent, but a background task that exists only to fail is not a thing to leave
/// running under a test that fails on crash-log entries. Teardown kills the process, which never raises Closed.
/// </para>
/// Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
[TestClass]
[CoversNode("aichat-conversation-view")]
public class ConversationViewJourneyTests : UiJourneyTestBase
{
    // Land straight on the conversation browser so the seeded row is one click from open.
    protected override string? LaunchTabKind => "AIChat";

    private const string ConversationId = "uitest-convo-1";

    /// <summary>Seeds a four-message conversation into the default workspace's store, with a file attached that is not on disk, so the
    /// browser lists a row we can open and the strip shows an attachment flagged missing — no provider needed, since we only read an
    /// existing transcript.</summary>
    protected override void SeedConfig(string configDir)
    {
        var dir = Path.Combine(configDir, "Contexts", "Default", "Conversations", ConversationId);
        Directory.CreateDirectory(dir);

        var now = DateTime.Now;
        var record = new
        {
            Id        = ConversationId,
            StartedAt = now.AddMinutes(-10),
            Title     = "Seeded UI conversation",
            Messages  = new object[]
            {
                new { Id = Guid.NewGuid().ToString(), Text = "first question",  IsUser = true,  Timestamp = now.AddMinutes(-10) },
                new { Id = Guid.NewGuid().ToString(), Text = "first answer",    IsUser = false, Timestamp = now.AddMinutes(-9) },
                new { Id = Guid.NewGuid().ToString(), Text = "second question", IsUser = true,  Timestamp = now.AddMinutes(-2) },
                new { Id = Guid.NewGuid().ToString(), Text = "second answer",   IsUser = false, Timestamp = now.AddMinutes(-1) },
            },
            Attachments = new[] { Path.Combine(configDir, "attached-but-gone.txt") },
            Context     = Array.Empty<object>(),
        };

        File.WriteAllText(Path.Combine(dir, "conversation.json"),
            JsonSerializer.Serialize(record, new JsonSerializerOptions { WriteIndented = true }));
    }

    [TestMethod]
    public void AiChat_Controls_RespondInOnePass()
    {
        // ── The browser ───────────────────────────────────────────────────────
        CheckPresent("The AI Chat page", "AiChatPage");
        Check("the seeded conversation row appears", () => WaitForId("AiChat_OpenConversation", 15) is not null);
        CheckPresent("The conversation list", "AiChat_Conversations");
        CheckPresent("Date filter", "AiChat_DateFilter");

        // Deletes the conversation's folder — and the transcript everything below reads.
        CheckPresent("Delete conversation", "AiChat_DeleteConversation");

        // The analysis overlay is modal: while it is up nothing behind it can be clicked. Opened and closed as a pair, with the button
        // that lives inside it checked while it is up. A fresh transcript has no analysis, so the overlay says why rather than listing one.
        CheckDoes("Analysis overlay opens", "AiChat_ShowAnalysis",
                  () => WaitForId("AiChat_CloseAnalysis", 4) is not null);
        CheckPresent("Open from the analysis overlay", "AiChat_AnalysisOpenConversation");
        CheckDoes("Analysis overlay closes", "AiChat_CloseAnalysis",
                  () => WaitForId("AiChat_CloseAnalysis", 3) is null);

        // ── Into the conversation ─────────────────────────────────────────────
        CheckDoes("Open the seeded conversation", "AiChat_OpenConversation",
                  () => WaitForId("Conversation_ToggleContext", 12) is not null);
        CheckPresent("The conversation", "ConversationView");
        CheckPresent("The thread", "Conversation_Thread");
        CheckPresent("The token footer", "Conversation_TokenFooter");

        // Rewind renders on the newest user message. Its presence is the end-to-end proof that the bubble template bound; pressing it
        // would truncate the transcript.
        CheckPresent("Rewind on the newest user message", "Conversation_Rewind");

        // ── Pinning a tab, its preview, and unpinning it ──────────────────────
        // The add-context menu lists the workspace's open tabs; the AI Chat browser is one, so it can be pinned without a drag.
        CheckDoes("Add context opens the source menu", "Conversation_AddContext",
                  () => MenuItemNamed("Open tabs", 6) is not null);
        Check("Open tabs lists the AI Chat browser", () => PickMenuItem("Open tabs") && MenuItemNamed("💬  AI Chat", 4) is not null);
        Check("Picking it pins it", () => PickMenuItem("AI Chat") && WaitForId("Conversation_ContextChip", 5) is not null);
        Check("the menu closes once a tab is picked", () => NoMenuOpen(5));

        // The browser offers no preview of its own, so the panel shows what the model is given of it.
        CheckDoes("Selecting the chip opens its preview", "Conversation_ContextChip",
                  () => WaitForId("Conversation_ClosePreview", 4) is not null);
        Check("the preview shows what the AI sees", () => WaitForName("What the AI sees:", 4) is not null);
        CheckDoes("Closing the preview deselects the chip", "Conversation_ClosePreview",
                  () => WaitForId("Conversation_ClosePreview", 2) is null);
        CheckDoes("Unpinning takes the chip away", "Conversation_ContextRemove",
                  () => WaitForId("Conversation_ContextChip", 2) is null);
        Check("unpinning does not close the browser's tab", () => WaitForId("TabItem_AIChat", 3) is not null);

        // The seeded attachment's file is not on disk; removing it takes its tile away.
        CheckDoes("Removing the attachment takes its tile away", "Conversation_AttachmentRemove",
                  () => WaitForId("Conversation_AttachmentRemove", 2) is null);

        // The disclosure arrow collapses the chips to a one-line summary. Chrome state, deliberately not persisted — but it hides the
        // Add-context button while collapsed, so it is flipped back after.
        CheckDoes("Collapse the context banner", "Conversation_ToggleContext",
                  () => WaitForId("Conversation_AddContext", 2) is null);
        CheckInvoke("Expand it again", "Conversation_ToggleContext");
        Check("Add context is available again", () => WaitForId("Conversation_AddContext", 4) is not null);

        // ── Back to the browser for a new thread ──────────────────────────────
        // New conversation lives on the browser page, and opening the seeded conversation moved us onto a tab of its own — the two are
        // different page kinds ("AIChat" and "Conversation"), so the browser's tab is unambiguous to click back to.
        CheckDoes("Return to the conversation browser", "TabItem_AIChat",
                  () => WaitForId("AiChat_NewConversation", 6) is not null);

        // The record is in-memory until a message is sent, and OnOwnerClosed bails on an empty transcript, so this writes nothing and
        // queues nothing.
        CheckInvoke("New conversation", "AiChat_NewConversation");

        AssertJourney();
    }
}
