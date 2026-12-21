using System;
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
/// A Word document is written in its body or in its pages' headers and footers, as Word's own are: whichever is not written in is drawn half
/// as strong and takes no caret, and two presses on it go into it. On paper there is neither, and everything is drawn as it is.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxModesTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>A document whose pages carry a header saying "letterhead", and whose body says "Body".</summary>
    private static readonly string Lettered =
        DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + $"<Relationship Id=\"rId1\" Type=\"{Relationships}/header\" Target=\"header1.xml\"/></Relationships>"
        + DocxPackageText.Header("/word/header1.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:hdr xmlns:w=\"{W}\" xmlns:r=\"{Relationships}\"><w:p><w:r><w:t>letterhead</w:t></w:r></w:p></w:hdr>"
        + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:document xmlns:w=\"{W}\" xmlns:r=\"{Relationships}\"><w:body><w:p><w:r><w:t>Body</w:t></w:r></w:p>"
        + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId1\"/></w:sectPr></w:body></w:document>";

    private static LayoutPiece Drawing(LayoutPiece root, string words)
    {
        foreach (var piece in root.SelfAndDescendants())
            if (piece.Words?.Glyphs.Text.Contains(words, StringComparison.Ordinal) == true) return piece;

        throw new AssertFailedException($"nothing draws \"{words}\" — the words drawn are: "
                                        + string.Join(" | ", root.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text)));
    }

    private static LayoutPoint Middle(LayoutPiece piece) => new(piece.Bounds.X + (piece.Bounds.Width / 2), piece.Bounds.Y + (piece.Bounds.Height / 2));

    /// <summary>Whether a part of the page holding <paramref name="piece"/> is drawn faint: half as strong, as what is not written in is.</summary>
    private static bool Faint(LayoutPiece piece)
    {
        for (var up = piece; up.Exists; up = up.Parent)
            if (up.Kind == DocxPieceKinds.Faint && up.Painting?.Opacity == 0.5) return true;

        return false;
    }

    /// <summary>Whether a caret may rest anywhere in the words <paramref name="piece"/> draws.</summary>
    private static bool TakesTheCaret(LayoutPiece root, LayoutPiece piece) =>
        piece.Part is { } part && root.Tree!.Stops.Any(stop => stop >= part.Start && stop <= part.Start + part.Length);

    [TestMethod]
    public void InTheBody_TheHeadersAreDrawnHalfAsStrong_AndTakeNoCaret() => UiThread.Run(() =>
    {
        MarkdownEditorHarness.Engine(Lettered, shown =>
        {
            var root = shown.Laid.Root;
            var (header, body) = (Drawing(root, "letterhead"), Drawing(root, "Body"));

            Assert.IsTrue(Faint(header), "the header is drawn faint while the body is written in");
            Assert.IsFalse(Faint(body), "and the body as it is");
            Assert.IsFalse(TakesTheCaret(root, header), "nowhere in the header takes the caret");
            Assert.IsTrue(TakesTheCaret(root, body), "while the body's words do");
        }, language: "docx");
    });

    [TestMethod]
    public void TwoPressesOnAHeader_GoIntoIt_TheBodyDrawnFaintInstead_AndTwoOnTheBodyComeBack() => UiThread.Run(() =>
    {
        MarkdownEditorHarness.Engine(Lettered, shown =>
        {
            shown.Engine.Input(new ContentPress(Middle(Drawing(shown.Laid.Root, "letterhead")), Clicks: 2));

            var root = shown.Laid.Root;
            var (header, body) = (Drawing(root, "letterhead"), Drawing(root, "Body"));
            Assert.IsFalse(Faint(header), "two presses on the header go into it: drawn as it is");
            Assert.IsTrue(Faint(body), "and the body faint");
            Assert.IsTrue(TakesTheCaret(root, header), "the header's words take the caret now");
            Assert.IsFalse(TakesTheCaret(root, body), "and the body's none");

            MarkdownEditorHarness.Type(shown, "X");
            var written = shown.Markdown[shown.Markdown.IndexOf("<w:hdr", StringComparison.Ordinal)..shown.Markdown.IndexOf("</w:hdr>", StringComparison.Ordinal)];
            StringAssert.Contains(written, "X", "and what is typed goes into the header, where the presses put the caret");

            shown.Engine.Input(new ContentPress(Middle(Drawing(shown.Laid.Root, "Body")), Clicks: 2));
            Assert.IsFalse(Faint(Drawing(shown.Laid.Root, "Body")), "two presses on the body come back to it");
            Assert.IsTrue(Faint(Drawing(shown.Laid.Root, "letterXhead")), "the header faint again, with what was typed in it");
        }, language: "docx");
    });

    [TestMethod]
    public void OnPaper_NothingIsFaint_AndTheHeadersAreAsTheyAre() => UiThread.Run(() =>
    {
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx")
            .Lay(ContentDocument.Of(Lettered), AvaloniaStyles.Light, 1000, readOnly: true);

        Assert.IsFalse(laid.Tree.Root.SelfAndDescendants().Any(piece => piece.Kind == DocxPieceKinds.Faint), "a page only read, as paper is, draws nothing faint");
    });
}
