using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// An OpenDocument's lists and fields as LibreOffice sets them: a list naming the outline style numbered by it, an item's later paragraph
/// standing where its words do, a paragraph's own indents set over its list's, numbers padded with noughts; a placeholder keeping its room and
/// printing nothing, a form's drop-down and check box shown as chosen, and a note with no citation written cited by its number.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class OdtListsAndFieldsTests
{
    private const string Head =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
        + "xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" "
        + "xmlns:field=\"urn:openoffice:names:experimental:ooo-ms-interop:xmlns:field:1.0\" office:version=\"1.3\">";

    private static string Document(string automatic, string body, string? styles = null) =>
        (styles ?? OdtTexts.Styles) + "\n" + Head + "<office:automatic-styles>" + automatic + "</office:automatic-styles><office:body><office:text>"
        + body + "</office:text></office:body></office:document-content>";

    private static List<LayoutPiece> Pieces(string source) =>
        [.. Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light).Root.SelfAndDescendants()];

    /// <summary>Every run of words drawn in the body, with where it stands.</summary>
    private static List<(string Text, LayoutRect At)> Drawn(string source) =>
        [.. Pieces(source).Where(piece => piece.Kind == OdtPieceKinds.Body).SelectMany(body => body.SelfAndDescendants())
                          .Where(piece => piece.Words is not null && piece.Words.Glyphs.Text.Trim().Length > 0)
                          .Select(piece => (piece.Words!.Glyphs.Text.Trim(), piece.Bounds))];

    private static LayoutRect At(List<(string Text, LayoutRect At)> drawn, string text) => drawn.First(each => each.Text == text).At;

    private static string Said(List<(string Text, LayoutRect At)> drawn) => string.Join(' ', drawn.Select(each => each.Text));

    [TestMethod]
    public void AListNamingTheOutlineStyle_IsNumberedByIt()
    {
        var drawn = Drawn(Document(string.Empty,
            "<text:list text:style-name=\"Outline\"><text:list-item><text:h text:style-name=\"Heading_20_1\" text:outline-level=\"1\">Chapter</text:h></text:list-item></text:list>"));

        Assert.IsFalse(Said(drawn).Contains('•'), "no bullet for a list style no list style element declares: " + Said(drawn));
        StringAssert.Contains(Said(drawn), "1.", "numbered as the outline numbers its first level");
    }

    [TestMethod]
    public void AnItemsLaterParagraph_StandsWhereItsWordsDo()
    {
        var drawn = Drawn(Document(string.Empty,
            "<text:list text:style-name=\"Bullets\"><text:list-item><text:p>First</text:p><text:p>Second</text:p></text:list-item></text:list>"));

        Assert.AreEqual(At(drawn, "First").Left, At(drawn, "Second").Left, 0.5, "under the item's words, not its bullet");
    }

    [TestMethod]
    public void AParagraphSayingItsOwnIndents_IsSetByThem_NotByItsList()
    {
        var drawn = Drawn(Document(
            "<style:style style:name=\"P1\" style:family=\"paragraph\"><style:paragraph-properties fo:margin-left=\"0cm\" fo:text-indent=\"0cm\"/></style:style>",
            "<text:p>Body</text:p><text:list text:style-name=\"Bullets\"><text:list-header><text:p text:style-name=\"P1\">Own</text:p></text:list-header></text:list>"));

        Assert.AreEqual(At(drawn, "Body").Left, At(drawn, "Own").Left, 0.5, "at the margin its own style says, as LibreOffice sets it");
    }

    [TestMethod]
    public void ANumberFormatWrittenWithNoughts_PadsTheNumber()
    {
        var drawn = Drawn(Document(
            "<text:list-style style:name=\"L1\"><text:list-level-style-number text:level=\"1\" style:num-format=\"001, 002, 003, ...\" style:num-suffix=\".\"/></text:list-style>",
            "<text:list text:style-name=\"L1\"><text:list-item><text:p>Item</text:p></text:list-item></text:list>"));

        StringAssert.Contains(Said(drawn), "001.");
    }

    [TestMethod]
    public void APlaceholder_KeepsItsRoom_AndPrintsNothing()
    {
        var drawn = Drawn(Document(string.Empty, "<text:p>Dear <text:placeholder text:placeholder-type=\"text\">&lt;NAME&gt;</text:placeholder> reader</text:p>"));
        var without = Drawn(Document(string.Empty, "<text:p>Dear  reader</text:p>"));

        Assert.IsFalse(Said(drawn).Contains("NAME", StringComparison.Ordinal), Said(drawn));
        Assert.IsTrue(At(drawn, "reader").Left > At(without, "reader").Left + 10, "the words after it as far along as they stand after it written");
    }

    [TestMethod]
    public void AFormsDropDown_ShowsItsChosenEntry_AndACheckBoxItsBox()
    {
        var said = Said(Drawn(Document(string.Empty,
            "<text:p>Year <field:fieldmark text:name=\"d\" field:type=\"vnd.oasis.opendocument.field.FORMDROPDOWN\">"
            + "<field:param field:name=\"Dropdown_ListEntry\" field:value=\"2019\"/><field:param field:name=\"Dropdown_ListEntry\" field:value=\"2020\"/>"
            + "<field:param field:name=\"Dropdown_Selected\" field:value=\"1\"/></field:fieldmark> and "
            + "<field:fieldmark text:name=\"c\" field:type=\"vnd.oasis.opendocument.field.FORMCHECKBOX\"><field:param field:name=\"Checkbox_Checked\" field:value=\"true\"/></field:fieldmark></text:p>")));

        StringAssert.Contains(said, "2020", "the entry chosen");
        Assert.IsFalse(said.Contains("2019", StringComparison.Ordinal), said);
        StringAssert.Contains(said, "☒", "a box crossed, for one checked");
    }

    [TestMethod]
    public void ANoteWithNoCitationWritten_IsCitedByItsNumber()
    {
        var styles = OdtTexts.Styles.Replace("</office:styles>",
            "<text:notes-configuration text:note-class=\"endnote\" style:num-format=\"i\" text:start-value=\"0\"/></office:styles>", StringComparison.Ordinal);

        var drawn = Drawn(Document(string.Empty,
            "<text:p>Cited<text:note text:id=\"e1\" text:note-class=\"endnote\"><text:note-citation/><text:note-body><text:p>Noted.</text:p></text:note-body></text:note></text:p>",
            styles));

        Assert.IsTrue(drawn.Exists(each => each.Text == "i"), "cited as the endnotes are numbered, in small roman: " + Said(drawn));
        StringAssert.Contains(Said(drawn), "Noted.");
    }
}
