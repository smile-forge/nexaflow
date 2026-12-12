using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// Where the page lets the caret stand in an OpenDocument, and that what is typed there is written there: the places the builder lays are the
/// places an edit writes at.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("writing-odt")]
public class OdtCaretPlacesTests
{
    [TestMethod]
    public void AnEmptyParagraphWrittenShut_TakesTheCaretWhereItsTagShuts_AndWhatIsTypedThere() => UiThread.Run(() =>
    {
        const string empty = "<text:p text:style-name=\"Text_20_body\"/>";
        var source = OdtTexts.Document.Replace("<text:p text:style-name=\"P2\">", empty + "<text:p text:style-name=\"P2\">", StringComparison.Ordinal);
        var shut = source.IndexOf(empty, StringComparison.Ordinal) + empty.Length - 2;
        var shown = Shown(source);

        shown.TakeCaret(shut);
        Assert.AreEqual(shut, shown.Caret, "the empty paragraph's own place, not the start of the one after it");

        shown.Type('Z');
        StringAssert.Contains(shown.Engine.EditedDocument.ToString(), "<text:p text:style-name=\"Text_20_body\">Z</text:p><text:p text:style-name=\"P2\">");
    });

    [TestMethod]
    public void ATabAParagraphOpensWith_IsAPlaceTheCaretStandsBefore() => UiThread.Run(() =>
    {
        var source = OdtTexts.Document.Replace("<text:p text:style-name=\"P2\">On a page", "<text:p text:style-name=\"P2\"><text:tab/>On a page", StringComparison.Ordinal);
        var tab = source.IndexOf("<text:tab/>On a page", StringComparison.Ordinal);
        var shown = Shown(source);

        shown.TakeCaret(tab);
        Assert.AreEqual(tab, shown.Caret, "before the tab, where the paragraph starts");

        shown.Type('Z');
        StringAssert.Contains(shown.Engine.EditedDocument.ToString(), "<text:p text:style-name=\"P2\">Z<text:tab/>On a page");
    });

    private static ShownEngine Shown(string source)
    {
        var shown = new ShownEngine(source, OdtParser.Language, room: 900);
        Assert.IsTrue(shown.Reread(TimeSpan.FromSeconds(30)), "the document was read");
        return shown;
    }
}
