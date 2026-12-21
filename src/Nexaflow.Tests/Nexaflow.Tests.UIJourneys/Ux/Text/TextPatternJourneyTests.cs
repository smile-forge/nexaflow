using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// A file opened as text is read by UI Automation as a document, as a screen reader reads it: the Text pattern of the surface it is
/// shown on gives back the file's text, whole, and a range of it read word by word. A file watched on disk is read again when another
/// program changes it while it is only read; while it is edited, what is edited stays and the change is said, and a save over the change
/// asks first — declined, the other program's words stay on disk; accepted, the edit is written.
/// </summary>
[TestClass]
[CoversNode("text-viewer")]
[CoversNode("content-text-automation")]
public class TextPatternJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("node:open-actions-2")]
    [JourneyCovers("node:text-viewer-func-monitoring")]
    public void A_file_opened_as_text_is_read_by_UI_Automation_as_a_document()
    {
        const string sample = "short_utf8_nobom.txt";
        var view = OpenFileVia(TestSampleData.Path("text"), sample, "ShowTextAction", "TextView");
        Assert.IsNotNull(view, "the file opens as text");

        var surface = WaitFor(() => view!.FindAllDescendants().FirstOrDefault(element => element.Patterns.Text.IsSupported), 5);
        Check("the surface the text is shown on offers the Text pattern", () => surface is not null);
        if (surface is null) { AssertJourney(); return; }

        var written = File.ReadAllText(Path.Combine(TestSampleData.Path("text"), sample)).ReplaceLineEndings("\n");
        var read = surface.Patterns.Text.Pattern.DocumentRange.GetText(-1).ReplaceLineEndings("\n");
        Check("its document is the file's text, whole", () => read.TrimEnd('\n') == written.TrimEnd('\n'));

        var first = surface.Patterns.Text.Pattern.DocumentRange.Clone();
        first.ExpandToEnclosingUnit(FlaUI.Core.Definitions.TextUnit.Word);
        var word = first.GetText(-1).Trim();
        Check($"a range of it is read a word at a time ('{word}')", () => word.Length > 0 && written.StartsWith(word, StringComparison.Ordinal));

        WatchedOnDisk();
        AssertJourney();
    }

    /// <summary>A file of the journey's own, opened as text and changed on disk by another program — as the journey's own writes are.</summary>
    private void WatchedOnDisk()
    {
        var folder  = TestTemp.CreateSubdirectory("ux-text-watched-").FullName;
        var watched = Path.Combine(folder, "watched.txt");
        File.WriteAllText(watched, "first words\n");

        var view = OpenFileVia(folder, "watched.txt", "ShowTextAction", "TextView");
        var surface = view is null ? null : WaitFor(() => view.FindAllDescendants().FirstOrDefault(element => element.Patterns.Text.IsSupported), 5);
        Check("the file to watch opens as text", () => surface is not null && WaitForFs(() => Shown(surface).Contains("first words"), 5));
        if (surface is null) return;

        File.WriteAllText(watched, "second words, from another program\n");
        Check("changed on disk while it is only read, it is read again", () => WaitForFs(() => Shown(surface).Contains("second words"), 10));

        CheckInvoke("Edit", "Text_EditToggle");
        Check("what is typed is in the page", () =>
        {
            surface.Click();
            Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.HOME);
            Keyboard.Type("mine ");
            Wait.UntilInputIsProcessed();
            return WaitForFs(() => Shown(surface).Contains("mine second words"), 5);
        });

        File.WriteAllText(watched, "third words, from another program\n");
        Check("changed on disk while it is edited, the change is said", () =>
            WaitForFs(() => MainWindow.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))
                                      .Any(text => text.Name?.Contains("changed on disk while you were editing", StringComparison.Ordinal) == true), 10));
        Check("and what is edited stays as it was", () => Shown(surface).Contains("mine second words") && !Shown(surface).Contains("third words"));

        Check("a save over the change asks first", () => PressNth("Text_Save", 0) && WaitForId("Chrome_ConfirmCancel", 5) is not null);
        CheckDoes("declined, the other program's words stay on disk", "Chrome_ConfirmCancel", () =>
            WaitForGone("Chrome_ConfirmCancel") && File.ReadAllText(watched) == "third words, from another program\n");
        Check("asked again and accepted, the edit is written", () =>
            PressNth("Text_Save", 0) && WaitForId("Chrome_ConfirmOk", 5) is { } ok && Click(ok)
            && WaitForFs(() => File.ReadAllText(watched).Contains("mine second words"), 10));
    }

    /// <summary>What the surface shows, read as a screen reader reads it.</summary>
    private static string Shown(AutomationElement surface) =>
        surface.Patterns.Text.Pattern.DocumentRange.GetText(-1);

    private static bool Click(AutomationElement element)
    {
        element.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
