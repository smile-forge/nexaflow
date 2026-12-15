using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A long Word document as it is shown: poured only as far as the reader reaches, the rest leaving room for about the pages it comes to, and
/// only the pages the reader reaches put together — each other one once the caret goes to it, or the screen comes to it, and every one once the
/// reader comes to the end.
/// </summary>
[TestClass]
[CoversNode("docx-editing")]
public class DocxPagesSeenTests
{
    private const int Pages = 12;

    /// <summary>Twelve pages, each starting with a page break and holding six lines that say which page and line they are.</summary>
    private static readonly string Long = Paged(Pages);

    /// <summary><paramref name="pages"/> pages, each starting with a page break and holding six lines that say which page and line they are.</summary>
    private static string Paged(int pages) => DocxEditsTests.Package(string.Concat(Enumerable.Range(1, pages).SelectMany(page => Enumerable.Range(1, 6).Select(line =>
        $"<w:p><w:r>{(line == 1 && page > 1 ? "<w:br w:type=\"page\"/>" : string.Empty)}<w:t xml:space=\"preserve\">Page{page} line{line} says what it says</w:t></w:r></w:p>"))));

    [TestMethod]
    public void ADocumentLongerThanAStretch_IsReadAndPouredOnlyAsFarAsTheReaderReaches_AndComingToTheEndReadsAndPoursTheRest() => UiThread.Run(() =>
    {
        // Longer than the stretches the engine reads ahead before anything is laid.
        const int pages = 400;
        var longer = Paged(pages);

        MarkdownEditorHarness.Engine(longer, shown =>
        {
            bool Laid(string words) => shown.Laid.Root.WordsAt(longer.IndexOf(words, StringComparison.Ordinal) + 1).Exists;
            List<LayoutPiece> Sheets() => [.. shown.Laid.Root.SelfAndDescendants().Where(piece => piece.Kind == DocxPieceKinds.Page)];

            var (first, stride) = (Sheets()[0].Bounds, Sheets()[1].Bounds.Y - Sheets()[0].Bounds.Y);
            Assert.IsTrue(shown.Engine.ReadingStopped, "opened at its top, only the start of it is read");
            Assert.IsTrue(Sheets().Count < pages / 4, $"and only the pages the reader reaches are poured: {Sheets().Count} of {pages}");
            Assert.AreEqual(pages * stride, shown.Laid.Height, pages * stride / 5, "the rest leaving room for about the pages they come to");
            Assert.IsTrue(Laid("Page1 line1"), "the first page is put together");

            for (var (step, was) = (0, -1.0); step < 60 && (shown.Laid.Height != was || shown.Engine.ReadingStopped); step++)
            {
                was = shown.Laid.Height;
                shown.Engine.View.OnScreen = new LayoutRect(0, Math.Max(shown.Laid.Height - 400, 0), first.Width, 400);
                MarkdownEditorHarness.Pump();
            }

            Assert.IsFalse(shown.Engine.ReadingStopped, "come to the end, all of it is read");
            Assert.AreEqual(pages, Sheets().Count, "and every page poured");
            Assert.AreEqual(pages * stride, shown.Laid.Height, 1, "standing as tall as its pages");
            Assert.IsTrue(Laid($"Page{pages} line6"), "the last page put together where the reader is");
        }, language: "docx");
    });

    [TestMethod]
    public void ALongDocument_PutsTogetherThePagesTheReaderReaches_AndEachOtherOnceTheyComeToIt() => UiThread.Run(() =>
    {
        MarkdownEditorHarness.Engine(Long, shown =>
        {
            bool Laid(string words) => shown.Laid.Root.WordsAt(Long.IndexOf(words, StringComparison.Ordinal) + 1).Exists;
            List<LayoutPiece> Sheets() => [.. shown.Laid.Root.SelfAndDescendants().Where(piece => piece.Kind == DocxPieceKinds.Page)];

            var (first, stride) = (Sheets()[0].Bounds, Sheets()[1].Bounds.Y - Sheets()[0].Bounds.Y);
            Assert.IsTrue(Sheets().Count < Pages, $"only the pages the reader reaches are poured: {Sheets().Count} of {Pages}");
            Assert.AreEqual(Pages * stride, shown.Laid.Height, Pages * stride / 5, "and the rest leave room for about the pages they come to");
            Assert.IsTrue(Laid("Page1 line1"), "the first page, where the reader is, is put together");
            Assert.IsFalse(Laid("Page9 line3"), "a page far down is not, until the reader comes to it");

            MarkdownEditorHarness.PlaceCaret(shown, Long.IndexOf("Page9 line3", StringComparison.Ordinal) + 2);
            MarkdownEditorHarness.Pump();
            Assert.IsTrue(Laid("Page9 line3"), "the caret put on it puts it together");
            Assert.AreEqual(Long.IndexOf("Page9 line3", StringComparison.Ordinal) + 2, shown.Engine.Editor.Caret, "and stands where it was put");

            shown.Engine.View.OnScreen = new LayoutRect(0, first.Y + (10 * stride), first.Width, 400);
            MarkdownEditorHarness.Pump();
            Assert.IsTrue(Laid("Page11 line4"), "the screen come to it puts it together");

            // Down to the end, as far as the document stands once the reader is there.
            for (var (step, was) = (0, -1.0); step < 20 && shown.Laid.Height != was; step++)
            {
                was = shown.Laid.Height;
                shown.Engine.View.OnScreen = new LayoutRect(0, Math.Max(shown.Laid.Height - 400, 0), first.Width, 400);
                MarkdownEditorHarness.Pump();

            }

            Assert.AreEqual(Pages, Sheets().Count, "come to the end, every page is poured");
            Assert.AreEqual(Pages * stride, shown.Laid.Height, 1, "and the document is as long as it was");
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
            var (poured, tall) = (Sheets(), shown.Laid.Height);
            foreach (var letter in "xyz")
            {
                MarkdownEditorHarness.Type(shown, letter.ToString());
                MarkdownEditorHarness.Pump();
            }

            Assert.IsTrue(Laid("Page9 line3xyz"), "the letters typed are laid where they were typed");
            Assert.AreEqual(At("Page9 line3xyz") + "Page9 line3xyz".Length, shown.Engine.Editor.Caret, "the caret stands after them");
            Assert.AreEqual(poured, Sheets(), "every page poured stands where it stood");
            Assert.AreEqual(tall, shown.Laid.Height, 1, "and the document is as long as it was");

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
