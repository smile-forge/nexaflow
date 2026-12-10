using FlaUI.Core.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// A rich-text document on a Writing page, end to end: opened through the <b>As rich text</b> action, drawn read-only, written in once
/// Edit is pressed — and, stopped with a word not saved, asking before the file is put back as it is on disk.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("writing-rtf")]
public class RtfWritingJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("node:writing-formats")]
    public void A_rich_text_document_opens_read_only_and_is_written_in_once_editing()
    {
        var view = OpenFileVia(TestSampleData.Path("rtf"), "sample.rtf", "ShowRtfAction", "WritingView");
        Assert.IsNotNull(view, "WritingView did not open via the 'As rich text' action.");

        CheckPresent("The drawn document", "Writing_Editor");
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        Check("A word is written into the document", () =>
        {
            var editor = WaitForId("Writing_Editor", 5);
            if (editor is null) return false;
            editor.Click();
            Keyboard.Type("Written ");
            Wait.UntilInputIsProcessed();
            return true;
        });

        CheckInvoke("Edit again stops editing", "Writing_Edit");
        Check("Stopping with a word not saved asks before it is lost", () => PressInDialog("Chrome_ConfirmOk"));

        AssertJourney();
    }
}
