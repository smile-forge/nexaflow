using System.IO;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// A file opened as text is read by UI Automation as a document, as a screen reader reads it: the Text pattern of the surface it is
/// shown on gives back the file's text, whole, and a range of it read word by word.
/// </summary>
[TestClass]
[CoversNode("text-viewer")]
[CoversNode("content-text-automation")]
public class TextPatternJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("node:open-actions-2")]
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

        AssertJourney();
    }
}
