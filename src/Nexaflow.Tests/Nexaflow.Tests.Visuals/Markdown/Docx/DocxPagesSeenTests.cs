using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A long Word document as it is shown: every page poured, so it stands as long as it is, but only the pages the reader reaches put
/// together — and each other one once the caret goes to it, or the screen comes to it.
/// </summary>
[TestClass]
[CoversNode("docx-editing")]
public class DocxPagesSeenTests
{
    private const int Pages = 12;

    /// <summary>Twelve pages, each starting with a page break and holding six lines that say which page and line they are.</summary>
    private static readonly string Long = DocxEditsTests.Package(string.Concat(Enumerable.Range(1, Pages).SelectMany(page => Enumerable.Range(1, 6).Select(line =>
        $"<w:p><w:r>{(line == 1 && page > 1 ? "<w:br w:type=\"page\"/>" : string.Empty)}<w:t xml:space=\"preserve\">Page{page} line{line} says what it says</w:t></w:r></w:p>"))));

    [TestMethod]
    public void ALongDocument_PutsTogetherThePagesTheReaderReaches_AndEachOtherOnceTheyComeToIt() => UiThread.Run(() =>
    {
        MarkdownEditorHarness.Engine(Long, shown =>
        {
            bool Laid(string words) => shown.Laid.Root.WordsAt(Long.IndexOf(words, StringComparison.Ordinal) + 1).Exists;
            List<LayoutPiece> Sheets() => [.. shown.Laid.Root.SelfAndDescendants().Where(piece => piece.Kind == DocxPieceKinds.Page)];

            Assert.AreEqual(Pages, Sheets().Count, "every page stands where it stands, put together or not");
            Assert.IsTrue(Laid("Page1 line1"), "the first page, where the reader is, is put together");
            Assert.IsFalse(Laid("Page9 line3"), "a page far down is not, until the reader comes to it");

            MarkdownEditorHarness.PlaceCaret(shown, Long.IndexOf("Page9 line3", StringComparison.Ordinal) + 2);
            MarkdownEditorHarness.Pump();
            Assert.IsTrue(Laid("Page9 line3"), "the caret put on it puts it together");
            Assert.AreEqual(Long.IndexOf("Page9 line3", StringComparison.Ordinal) + 2, shown.Engine.Editor.Caret, "and stands where it was put");

            var eleventh = Sheets()[10].Bounds;
            shown.Engine.View.OnScreen = new LayoutRect(0, eleventh.Y, eleventh.Width, 400);
            MarkdownEditorHarness.Pump();
            Assert.IsTrue(Laid("Page11 line4"), "the screen come to it puts it together");
            Assert.AreEqual(Pages, Sheets().Count, "and the document is as long as it was");
        }, language: "docx");
    });

    [TestMethod]
    public void LettersTypedOnAFarPage_AreLaidThere_AndEveryOtherPageComesTogetherWhereTheReaderGoes() => UiThread.Run(() =>
    {
        MarkdownEditorHarness.Engine(Long, shown =>
        {
            int At(string words) => shown.Engine.WrittenSource.IndexOf(words);
            bool Laid(string words) => shown.Laid.Root.WordsAt(At(words) + 1).Exists;
            int Sheets() => shown.Laid.Root.SelfAndDescendants().Count(piece => piece.Kind == DocxPieceKinds.Page);

            MarkdownEditorHarness.PlaceCaret(shown, At("Page9 line3") + "Page9 line3".Length);
            MarkdownEditorHarness.Pump();
            foreach (var letter in "xyz")
            {
                MarkdownEditorHarness.Type(shown, letter.ToString());
                MarkdownEditorHarness.Pump();
            }

            Assert.IsTrue(Laid("Page9 line3xyz"), "the letters typed are laid where they were typed");
            Assert.AreEqual(At("Page9 line3xyz") + "Page9 line3xyz".Length, shown.Engine.Editor.Caret, "the caret stands after them");
            Assert.AreEqual(Pages, Sheets(), "every page stands where it stood");

            MarkdownEditorHarness.PlaceCaret(shown, At("Page3 line2") + 2);
            MarkdownEditorHarness.Pump();
            Assert.IsTrue(Laid("Page3 line2"), "a page before the one typed on comes together where the caret goes to it");

            MarkdownEditorHarness.Type(shown, "w");
            MarkdownEditorHarness.Pump();
            MarkdownEditorHarness.PlaceCaret(shown, At("Page9 line3xyz") + 2);
            MarkdownEditorHarness.Pump();
            Assert.IsTrue(Laid("Page9 line3xyz"), "and the page typed on before, kept through a letter typed before it, comes together as it reads now");
            Assert.AreEqual(At("Page9 line3xyz") + 2, shown.Engine.Editor.Caret, "the caret standing where it was put");
        }, language: "docx");
    });

    [TestMethod]
    public void APictureOfALongDocument_IsEveryPagePutTogether() => UiThread.Run(() =>
    {
        MarkdownEditorHarness.Engine(Long, shown =>
        {
            var whole = shown.Engine.LaidOut(shown.Current, readOnly: true);
            Assert.IsTrue(whole.Root.WordsAt(Long.IndexOf("Page12 line6", StringComparison.Ordinal) + 1).Exists, "a picture, to print or to keep, holds every page");
            Assert.IsNull(whole.Reached, "and says nothing of a reader's reach");
        }, language: "docx");
    });
}
