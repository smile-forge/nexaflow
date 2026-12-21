using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A line is set in the order it is read, as Word sets it: right-to-left words from the right, a number among them keeping its digits'
/// order, left-to-right words among them theirs — and a right-to-left paragraph's whole line from its right, against its start there.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxRightToLeftTests
{
    private const string Shalom = "שלום";
    private const string Olam = "עולם";

    [TestMethod]
    public void ARightToLeftParagraph_StandsAgainstItsRight_ItsWordsReadFromThere() => UiThread.Run(() =>
    {
        var pieces = Lay($"<w:p><w:pPr><w:bidi/></w:pPr><w:r><w:rtl/><w:t xml:space=\"preserve\">{Shalom} {Olam}</w:t></w:r></w:p>"
                         + $"<w:p><w:r><w:t xml:space=\"preserve\">{Shalom} {Olam}</w:t></w:r></w:p>");
        var read = pieces.Where(piece => piece.Text.Contains(Shalom)).ToList();
        var second = pieces.Where(piece => piece.Text.Contains(Olam)).ToList();

        Assert.IsTrue(read[0].Left > second[0].Left, "read from the right, its first word stands right of its second");
        Assert.IsTrue(read[0].Right > read[1].Right + 200, "its line stands against the paragraph's start, at the right, where a left-to-right one is set from the left");
    });

    [TestMethod]
    public void ANumberAmongRightToLeftWords_StandsBetweenThemAsRead_ItsDigitsInOrder() => UiThread.Run(() =>
    {
        var pieces = Lay($"<w:p><w:r><w:t xml:space=\"preserve\">{Shalom} </w:t></w:r><w:r><w:t xml:space=\"preserve\">1984 </w:t></w:r>"
                         + $"<w:r><w:t>{Olam}</w:t></w:r></w:p>");

        double At(string text) => pieces.Single(piece => piece.Text.Contains(text)).Left;
        Assert.IsTrue(At(Olam) < At("1984") && At("1984") < At(Shalom),
            "a left-to-right paragraph still reads its right-to-left words from the right: the last written stands leftmost, the number between");
    });

    [TestMethod]
    public void LeftToRightWordsInARightToLeftParagraph_KeepTheirOrder_AmongItsWordsReadFromTheRight() => UiThread.Run(() =>
    {
        var pieces = Lay($"<w:p><w:pPr><w:bidi/></w:pPr><w:r><w:rtl/><w:t xml:space=\"preserve\">{Shalom} </w:t></w:r>"
                         + "<w:r><w:t xml:space=\"preserve\">Microsoft Word </w:t></w:r><w:r><w:rtl/><w:t>" + Olam + "</w:t></w:r></w:p>");

        double At(string text) => pieces.Single(piece => piece.Text.Contains(text)).Left;
        Assert.IsTrue(At(Olam) < At("Microsoft") && At("Microsoft") < At(Shalom), "the English stands between the Hebrew words it was written between");
        Assert.IsTrue(At("Microsoft") <= At("Word"), "and reads from the left within itself");
    });

    [TestMethod]
    public void ATableSetRightToLeft_StandsItsFirstColumnAtTheRight() => UiThread.Run(() =>
    {
        static string Table(string properties) =>
            $"<w:tbl><w:tblPr>{properties}<w:tblW w:w=\"4000\" w:type=\"dxa\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>"
            + "<w:tr><w:tc><w:p><w:r><w:t>First</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Second</w:t></w:r></w:p></w:tc></w:tr></w:tbl>";

        var across = Lay(Table("<w:bidiVisual/>"));
        var along = Lay(Table(""));

        double At(List<(string Text, double Left, double Right)> pieces, string text) => pieces.Single(piece => piece.Text.Contains(text)).Left;
        Assert.IsTrue(At(across, "First") > At(across, "Second"), "its first column stands at the right, the second left of it");
        Assert.IsTrue(At(along, "First") < At(along, "Second"));
        Assert.IsTrue(At(across, "First") > At(along, "Second"), "it stands from the right edge of the room it is set in");
    });

    /// <summary>The words drawn when <paramref name="body"/> is laid, each with where it stands.</summary>
    private static List<(string Text, double Left, double Right)> Lay(string body)
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + body + "</w:body></w:document>";
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);
        return [.. laid.Tree.Root.SelfAndDescendants().Where(piece => piece.Words is not null)
                    .Select(piece => (piece.Words!.Glyphs.Text, piece.Bounds.Left, piece.Bounds.Right))];
    }
}
