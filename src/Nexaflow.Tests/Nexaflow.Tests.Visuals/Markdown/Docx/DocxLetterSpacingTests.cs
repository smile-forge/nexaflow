using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A run's letters are drawn as Word draws them: the room its spacing says after each (<c>w:spacing</c>), and as wide as its scale says
/// (<c>w:w</c>) — so the words after it stand where its letters end, with no gap left at its end and none closed up inside it.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxLetterSpacingTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static string Document(string look) =>
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
        + $"<w:document xmlns:w=\"{W}\"><w:body>"
        + "<w:p><w:r><w:t>Spaced</w:t></w:r></w:p>"
        + $"<w:p><w:r><w:rPr>{look}</w:rPr><w:t>Spaced</w:t></w:r><w:r><w:t xml:space=\"preserve\"> after</w:t></w:r></w:p>"
        + "</w:body></w:document>";

    /// <summary>The words pieces of the first page, top to bottom and left to right, each where it stands and the run it draws.</summary>
    private static List<LayoutPiece> Words(string package)
    {
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        return [.. page.SelfAndDescendants().Where(piece => piece.Words is { } words && words.Glyphs.Text.Trim().Length > 0)
                   .OrderBy(piece => Math.Round(piece.Bounds.Y)).ThenBy(piece => piece.Bounds.X)];
    }

    [TestMethod]
    public void ARunSpacedOut_HasTheRoomItSaysAfterEachLetter_AndTheWordsAfterItStandWhereItEnds() => UiThread.Run(() =>
    {
        var words = Words(Document("<w:spacing w:val=\"200\"/>"));
        var (plain, spaced, after) = (words[0].Words!.Glyphs, words[1].Words!.Glyphs, words[2]);
        var room = DocxUnits.Dip(10);

        for (var letter = 1; letter < 6; letter++)
            Assert.AreEqual(plain.LetterAt(letter).X + (letter * room), spaced.LetterAt(letter).X, 0.75, $"letter {letter} stands the room of each before it further on");

        // A letter's box takes in the room after it.
        Assert.AreEqual(words[1].Bounds.X + spaced.LetterAt(5).Right, after.Bounds.X, 1.5, "the words after it start where its last letter's room ends");
    });

    [TestMethod]
    public void ARunDrawnCloser_HasItsLettersCloserTogether() => UiThread.Run(() =>
    {
        var words = Words(Document("<w:spacing w:val=\"-20\"/>"));
        Assert.AreEqual(words[0].Words!.Glyphs.LetterAt(5).X - (5 * DocxUnits.Dip(1)), words[1].Words!.Glyphs.LetterAt(5).X, 0.75);
    });

    [TestMethod]
    public void ARunScaled_IsDrawnAsWideAsItsScaleSays_AndTheWordsAfterItStandWhereItEnds() => UiThread.Run(() =>
    {
        var words = Words(Document("<w:w w:val=\"200\"/>"));
        var (plain, scaled, after) = (words[0], words[1], words[2]);

        Assert.AreEqual(plain.Bounds.Width * 2, scaled.Bounds.Width, 2, "twice as wide");
        Assert.AreEqual(scaled.Bounds.Right, after.Bounds.X, 2, "the words after it start where it ends");
    });

    [TestMethod]
    public void ALineSpacedAsAMultiple_HasItsWordsWhereSingleSpacingPutsThem_AndTheRoomItGainsBelowThem() => UiThread.Run(() =>
    {
        static List<LayoutPiece> Spaced(int line) => Words(
            DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
            + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\" w:line=\"{line}\" w:lineRule=\"auto\"/></w:pPr>"
            + "<w:r><w:t>first</w:t></w:r><w:br/><w:r><w:t>second</w:t></w:r></w:p></w:body></w:document>");

        var (single, wider) = (Spaced(240), Spaced(480));
        Assert.AreEqual(single[0].Bounds.Y, wider[0].Bounds.Y, 0.5, "the first line's words stand where single spacing puts them");

        var pitch = single[1].Bounds.Y - single[0].Bounds.Y;
        Assert.AreEqual(pitch * 2, wider[1].Bounds.Y - wider[0].Bounds.Y, 1, "the second a line twice as tall further down");
    });

    [TestMethod]
    public void ARunIsKerned_OnlyFromTheSizeItsKernSays() => UiThread.Run(() =>
    {
        static double Width(string look) => Words(
            DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
            + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:rPr><w:rFonts w:ascii=\"Arial\" w:hAnsi=\"Arial\"/><w:sz w:val=\"24\"/>{look}</w:rPr>"
            + "<w:t>AVAVAVAVAVAVAVAV To Ty Yo</w:t></w:r></w:p></w:body></w:document>")[0].Bounds.Width;

        var (plain, kerned, tooSmall) = (Width(""), Width("<w:kern w:val=\"2\"/>"), Width("<w:kern w:val=\"48\"/>"));
        Assert.IsTrue(kerned < plain - 2, $"kerned from 1pt, a 12pt run's pairs close up ({kerned} against {plain})");
        Assert.AreEqual(plain, tooSmall, 0.01, "kerned only from 24pt, a 12pt run is not");
    });
}
