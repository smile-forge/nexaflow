using FlaUI.Core.Input;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the Email viewer: opens the sample message via the explicit <b>"OpenAsEmailAction"</b>
/// ActionStrip button, then walks the body-view toolbar, the raw-header expander and the zoom, and opens the
/// attachment, soft-asserting each so one gap doesn't hide the rest. A "?" search from the AI bar finds what the message holds — an
/// attachment by its name — and an Outlook .msg opens by double-click as the .eml does.
/// <para>
/// "Open in browser" is deliberately not invoked: it writes a temp file and hands it to the shell's WebView2
/// tab, which is a second live surface this journey has no business spawning. That it is offered only for a
/// message with an HTML body is asserted against the view-model instead.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("email")]
public class EmailJourneyTests : UiJourneyTestBase
{
    /// <summary>A message opened by double-click, then the same message's controls through the explicit As Email action.</summary>
    [TestMethod]
    [CoversNode("email-ui")]
    [CoversNode("email-open")]
    [JourneyCovers("node:email-open")]
    [JourneyCovers("node:email-find")]
    public void A_message_opens_by_double_click_or_action_its_views_answer_and_a_search_finds_its_attachment()
    {
        RunStep("a .eml opens by double-click with its envelope rendered", EmlOpensWithEnvelope);
        RunStep("an Outlook .msg opens by double-click", MsgOpensByDoubleClick);
        RunStep("the viewer's body views and headers", ViewerControls);
        AssertJourney();
    }

    /// <summary>
    /// The default-open route: double-clicking a <c>.eml</c> opens it in <c>EmailView</c> (→ <c>/email</c> →
    /// <c>OpenAsEmailAction</c>) with its envelope rendered.
    /// </summary>
    private void EmlOpensWithEnvelope()
    {
        NavigateFileBrowserTo(TestSampleData.Path("email"));

        var row = WaitForName("simple.eml", 10);
        Assert.IsNotNull(row, "simple.eml not found in the file list.");
        row!.DoubleClick();
        Wait.UntilInputIsProcessed();

        Assert.IsNotNull(WaitForId("EmailView", 15), "Double-clicking the .eml did not open the Email viewer.");
        Assert.IsNotNull(WaitForName("Quarterly report", 8), "The message subject was not rendered in the Email viewer.");
        Assert.IsFalse(App.HasExited, "App crashed while opening the email.");
    }

    /// <summary>The .msg mapping: double-clicking an Outlook message opens it in the Email viewer too.</summary>
    private void MsgOpensByDoubleClick()
    {
        NavigateFileBrowserTo(TestSampleData.Path("email"));
        var row = WaitForName("outlook.msg", 10);
        Assert.IsNotNull(row, "outlook.msg not found in the file list.");
        row!.DoubleClick();
        Wait.UntilInputIsProcessed();
        Assert.IsNotNull(WaitForId("EmailView", 15), "Double-clicking the .msg did not open the Email viewer.");
    }

    private void ViewerControls()
    {
        var view = OpenFileVia(TestSampleData.Path("email"), "simple.eml", "OpenAsEmailAction", "EmailView");
        Assert.IsNotNull(view, "EmailView did not open via the 'As Email' action.");

        // The envelope and the rendered body are up before anything is clicked; an HTML body earns the browser copy.
        CheckPresent("All headers expander", "Email_AllHeaders");
        CheckPresent("Rendered body", "Email_RenderedBody");
        CheckPresent("Open in browser", "Email_OpenInBrowser");

        // Body views — simple.eml is multipart/alternative, so all three buttons are earned, and each brings up its own surface.
        CheckDoes("Plain text view", "Email_PlainText", () => WaitForId("Email_PlainTextBody", 3) is not null);
        CheckDoes("HTML source view", "Email_HtmlSource", () => WaitForId("Email_HtmlSourceBody", 3) is not null);
        CheckDoes("Rendered view", "Email_Rendered", () => WaitForId("Email_RenderedBody", 3) is not null);

        CheckDoes("Expand all headers", "Email_AllHeaders", () => WaitForId("Email_HeaderRow", 3) is not null);

        // The body's zoom: a preset picked from the chip has to land, then the default is put back.
        CheckInvoke("Zoom label (opens the preset popup)", "Email_ZoomLabel");
        CheckDoes("Zoom 120% applies", "Email_Zoom120", () => ZoomLabelReads("Email", "120%"));
        CheckInvoke("Zoom label (reopen)", "Email_ZoomLabel");
        CheckDoes("Zoom 100% restores the default", "Email_Zoom100", () => ZoomLabelReads("Email", "100%"));

        // "?" from the AI bar searches what the message shows, its attachments by name among it.
        Check("'?notes' finds the attachment by its name, with a match to step to", () =>
            AskTheAiBar("?notes") && WaitForId("Email_SearchNext", 5) is not null);
        CheckDoes("Clearing the search puts the chip away", "Email_SearchClear", () => WaitForGone("Email_SearchStatus"));

        // Last, because it leaves the message: the attachment's tile opens notes.txt, inside the message, in its own viewer.
        CheckDoes("Attachment tile opens its attachment", "Email_AttachmentTile", () => WaitForId("TextView", 10) is not null);
    }
}

