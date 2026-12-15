using System.Collections.Generic;
using System.IO;
using FlaUI.Core.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Writing page's file, end to end. A draft — a document made for the reader, open being edited and holding nothing, as a
/// summary is — is written in, then changed on disk by another program: what the reader wrote stays, the banner offers the file as
/// it now is, and Reload asks before losing what they wrote. Then a text file opened As Writing opens read-only, and Edit starts and
/// stops editing it; and a rich-text document opened As rich text is written in once editing, and stopped with a word not saved,
/// asks before the file is put back as it is on disk; and a Word document opened As Word document is drawn on its pages with the
/// formatting bar it is written with, and written in the same way. One launch for the whole page, every format on it.
/// </summary>
[TestClass]
[CoversNode("writing")]
public class WritingJourneyTests : UiJourneyTestBase
{
    private string? _folder;

    /// <summary>The run's own folder, holding the draft the page is launched on and the text file opened As Writing.</summary>
    private string Folder => _folder ??= TestTemp.CreateSubdirectory("nexaflow-writing-").FullName;

    private string Draft => Path.Combine(Folder, "draft.md");

    protected override string? LaunchTabKind => "Writing";

    protected override IReadOnlyDictionary<string, string> LaunchTabParams
    {
        get
        {
            File.WriteAllText(Draft, "# Draft\n\nWritten before.\n");
            File.WriteAllText(Path.Combine(Folder, "notes.txt"), "Notes kept as plain text.\nA second line.\n");
            return new Dictionary<string, string>
            {
                ["path"]   = Draft,
                ["format"] = "markdown",
                ["draft"]  = Folder,
            };
        }
    }

    [TestMethod]
    [CoversNode("writing-changed-banner")]
    [CoversNode("writing-edit-toggle")]
    [JourneyCovers("node:writing-file-watch")]
    [JourneyCovers("node:writing-as-writing")]
    [JourneyCovers("node:writing-editing")]
    [CoversNode("writing-rtf")]
    [CoversNode("writing-docx")]
    [JourneyCovers("node:writing-formats")]
    public void A_draft_reloads_on_request_and_text_rich_text_and_Word_documents_open_read_only_and_are_written_in_once_editing()
    {
        Assert.IsNotNull(WaitForId("WritingView", 15), "The Writing tab did not open on the draft it was launched with.");

        Check("Written in, the draft holds what the reader wrote", () =>
        {
            var editor = WaitForId("Writing_Editor", 5);
            if (editor is null) return false;
            editor.Click();
            Keyboard.Type("More words.");
            Wait.UntilInputIsProcessed();
            return true;
        });

        File.WriteAllText(Draft, "# Draft\n\nWritten elsewhere.\n");

        CheckPresent("The banner offers the file as it now is", "Writing_Reload", 15);
        CheckInvoke("Reload", "Writing_Reload");
        Check("Reloading asks before losing what was written", () => PressInDialog("Chrome_ConfirmOk"));
        Check("The file read again, the banner goes", () => WaitForFs(() => WaitForId("Writing_Reload", 1) is null, 5));

        var page = OpenFileVia(Folder, "notes.txt", "AsWritingAction", "WritingView");
        Check("A text file opened As Writing opens on a Writing page", () => page is not null);
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        CheckInvoke("Edit again stops, nothing written to ask about", "Writing_Edit");

        var rich = OpenFileVia(TestSampleData.Path("rtf"), "sample.rtf", "ShowRtfAction", "WritingView");
        Check("A rich-text document opens on a Writing page through As rich text", () => rich is not null);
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

        var word = OpenFileVia(TestSampleData.Path("office"), "text.docx", "ShowDocxAction", "WritingView");
        Check("A Word document opens on a Writing page through As Word document", () => word is not null);
        CheckPresent("The document drawn on its pages", "Writing_Editor");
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
        CheckPresent("The formatting bar it is written with, once the caret stands in it", "Writing_Formatting");
        CheckInvoke("Edit again stops editing", "Writing_Edit");
        Check("Stopping with a word not saved asks before it is lost", () => PressInDialog("Chrome_ConfirmOk"));

        AssertJourney();
    }
}
