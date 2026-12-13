using System;
using System.Collections.Generic;
using System.Linq;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A Word document typed in is laid as it would be laid from nothing: what is kept of a block's laying from one keystroke to the next — a
/// header showing the page's number, a table's cells, the notes — set down again for where it now stands, every piece where it would be
/// and standing for what it would.
/// </summary>
[TestClass]
[CoversNode("docx-editing")]
public class DocxKeptLayingTests
{
    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    private static readonly string Sample =
        DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + $"<Relationship Id=\"rId1\" Type=\"{Relationships}header\" Target=\"header1.xml\"/>"
        + $"<Relationship Id=\"rId2\" Type=\"{Relationships}footnotes\" Target=\"footnotes.xml\"/>"
        + $"<Relationship Id=\"rId3\" Type=\"{Relationships}endnotes\" Target=\"endnotes.xml\"/>"
        + "</Relationships>"
        + DocxPackageText.Header("/word/header1.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:hdr {Namespaces}><w:p><w:r><w:t xml:space=\"preserve\">Page </w:t></w:r><w:fldSimple w:instr=\"PAGE\"><w:r><w:t>1</w:t></w:r></w:fldSimple></w:p></w:hdr>"
        + DocxPackageText.Header("/word/footnotes.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:footnotes {Namespaces}><w:footnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:footnote>"
        + "<w:footnote w:id=\"1\"><w:p><w:r><w:footnoteRef/></w:r><w:r><w:t xml:space=\"preserve\"> A footnote.</w:t></w:r></w:p></w:footnote></w:footnotes>"
        + DocxPackageText.Header("/word/endnotes.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:endnotes {Namespaces}><w:endnote w:type=\"separator\" w:id=\"-1\"><w:p><w:r><w:separator/></w:r></w:p></w:endnote>"
        + "<w:endnote w:id=\"1\"><w:p><w:r><w:endnoteRef/></w:r><w:r><w:t xml:space=\"preserve\"> An endnote.</w:t></w:r></w:p></w:endnote></w:endnotes>"
        + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:document {Namespaces}><w:body>"
        + "<w:p><w:r><w:t>First paragraph of the body.</w:t></w:r></w:p>"
        + "<w:tbl><w:tblGrid><w:gridCol w:w=\"4000\"/><w:gridCol w:w=\"4000\"/></w:tblGrid>"
        + "<w:tr><w:tc><w:p><w:r><w:t>Cell one</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Cell two</w:t></w:r></w:p></w:tc></w:tr>"
        + "<w:tr><w:tc><w:p><w:r><w:t>Cell three</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Cell four</w:t></w:r></w:p></w:tc></w:tr></w:tbl>"
        + "<w:p><w:r><w:t>Noted</w:t></w:r><w:r><w:footnoteReference w:id=\"1\"/></w:r><w:r><w:endnoteReference w:id=\"1\"/></w:r></w:p>"
        + "<w:p><w:r><w:br w:type=\"page\"/></w:r><w:r><w:t>Second page.</w:t></w:r></w:p>"
        + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId1\"/><w:pgSz w:w=\"12240\" w:h=\"15840\"/>"
        + "<w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\"/></w:sectPr>"
        + "</w:body></w:document>";

    [TestMethod]
    public void EveryLetterTyped_IsLaidAsTheDocumentLaidFromNothing() => UiThread.Run(() =>
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = EditState.For(Sample);
        engine.Lay("docx", state, AvaloniaStyles.Light, 1000, false);

        foreach (var (what, after) in new[] { ("a cell", "Cell one"), ("a cell of the last row, the row above it kept", "Cell four"), ("a cell beside another", "Cell two"), ("the first paragraph", "First"), ("the noted paragraph", "Noted"), ("the second page", "Second") })
        {
            for (var letter = 0; letter < 3; letter++)
            {
                var at = state.Document.IndexOf(after) + after.Length;
                state = state.MoveCaretTo(at).Write("x");

                var typed = engine.Lay("docx", state, AvaloniaStyles.Light, 1000, false);
                var fresh = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", EditState.For(state.Document), AvaloniaStyles.Light, 1000, false);

                Same(fresh, typed, $"letter {letter + 1} typed in {what}");
            }
        }
    });

    private static void Same(Laid expected, Laid actual, string what)
    {
        Assert.AreEqual(expected.Size, actual.Size, $"{what}: size");

        var want = expected.Root.SelfAndDescendants().ToList();
        var got = actual.Root.SelfAndDescendants().ToList();
        Assert.AreEqual(want.Count, got.Count, $"{what}: pieces");

        for (var at = 0; at < want.Count; at++)
        {
            var (a, b) = (want[at], got[at]);
            Assert.AreEqual(a.Kind, b.Kind, $"{what}: piece {at}");
            Assert.AreEqual(a.Bounds, b.Bounds, $"{what}: where piece {at} ({a.Kind}) stands");
            Assert.AreEqual(Span(a.Part), Span(b.Part), $"{what}: what piece {at} ({a.Kind}) stands for");
        }

        CollectionAssert.AreEqual(expected.Places.Select(place => (place.Offset, place.Trailing)).ToList(),
                                  actual.Places.Select(place => (place.Offset, place.Trailing)).ToList(), $"{what}: caret places");
    }

    private static (int, int)? Span(ISourcePart? part) => part is null ? null : (part.Start, part.Length);
}
