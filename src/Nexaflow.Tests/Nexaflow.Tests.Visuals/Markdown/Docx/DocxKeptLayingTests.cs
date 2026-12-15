using System;
using System.Collections.Generic;
using System.Linq;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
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

    internal static readonly string Sample =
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
        var state = WrittenState.AtEnd(Sample);
        engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        foreach (var (what, after) in new[] { ("a cell", "Cell one"), ("a cell of the last row, the row above it kept", "Cell four"), ("a cell beside another", "Cell two"), ("the first paragraph", "First"), ("the noted paragraph", "Noted"), ("the second page", "Second") })
        {
            for (var letter = 0; letter < 3; letter++)
            {
                var at = state.Document.IndexOf(after) + after.Length;
                state = state.MoveCaretTo(at).OnceWritten(w => w.Writing("x"));

                var typed = engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);
                var fresh = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false);

                Same(fresh, typed, $"letter {letter + 1} typed in {what}");
            }
        }
    });

    [TestMethod]
    public void InALongTable_ALetterTypedInOneRow_LaysThatRow_AndEveryOtherRowIsTheRowItWasLaidAs() => UiThread.Run(() =>
    {
        var rows = string.Concat(Enumerable.Range(0, 60).Select(row => $"<w:tr><w:tc><w:p><w:r><w:t>Row {row}</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Beside {row}</w:t></w:r></w:p></w:tc></w:tr>"));
        var document = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                       + $"<w:document {Namespaces}><w:body><w:tbl><w:tblGrid><w:gridCol w:w=\"4000\"/><w:gridCol w:w=\"4000\"/></w:tblGrid>{rows}</w:tbl>"
                       + "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\"/></w:sectPr>"
                       + "</w:body></w:document>";

        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(document);
        var before = Rows(engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State));

        for (var letter = 0; letter < 3; letter++)
        {
            state = state.MoveCaretTo(state.Document.IndexOf("Row 30") + "Row 30".Length).OnceWritten(w => w.Writing("x"));
            var typed = engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);
            var fresh = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false);
            Same(fresh, typed, $"letter {letter + 1} typed in the row");

            var after = Rows(typed);
            Assert.AreEqual(before.Count, after.Count, "as many rows as before");
            for (var row = 0; row < after.Count; row++)
                if (row == 30) Assert.AreNotSame(before[row], after[row], "the row written in is laid again");
                else Assert.AreSame(before[row], after[row], $"row {row}, not written in, is the very row it was laid as");

            before = after;
        }

        // The trees of a table's rows, in order, as the pages put them down.
        static List<LayoutTree> Rows(Laid laid) =>
            [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == DocxPieceKinds.Row && piece.IsMountRoot).Select(piece => piece.Tree!)];
    });

    [TestMethod]
    public void ARowPutIn_OrTakenOut_IsLaidAsTheDocumentLaidFromNothing() => UiThread.Run(() =>
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(Sample);
        engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        var row = "<w:tr><w:tc><w:p><w:r><w:t>Put in</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Beside it</w:t></w:r></w:p></w:tc></w:tr>";
        var at = state.Document.IndexOf("<w:tr><w:tc><w:p><w:r><w:t>Cell three");

        state = state.MoveCaretTo(at).OnceWritten(w => w.Writing(row));
        Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false),
             engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State), "a row put in");

        state = state.Select(at, row.Length).OnceWritten(w => w.Writing(string.Empty));
        Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false),
             engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State), "the row taken out again");
    });

    [TestMethod]
    public void AParagraphPutIn_ALetterTypedAfterIt_AndTheParagraphTakenOut_AreLaidAsTheDocumentLaidFromNothing() => UiThread.Run(() =>
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(Sample);
        engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        void Laid(string what) =>
            Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false),
                 engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State), what);

        // A paragraph put in before every other block moves each of them a place along among the document's parts.
        var paragraph = "<w:p><w:r><w:t>Put in</w:t></w:r></w:p>";
        var at = state.Document.ToString().IndexOf("<w:p", state.Document.ToString().IndexOf("<w:body>", StringComparison.Ordinal), StringComparison.Ordinal);

        state = state.MoveCaretTo(at).OnceWritten(w => w.Writing(paragraph));
        Laid("a paragraph put in first");

        foreach (var after in new[] { "Second", "Cell four", "Put in" })
        {
            state = state.MoveCaretTo(state.Document.ToString().IndexOf(after, StringComparison.Ordinal) + after.Length).OnceWritten(w => w.Writing("x"));
            Laid($"a letter typed after {after}, the paragraph put in before it");
        }

        var put = state.Document.ToString().IndexOf("<w:p><w:r><w:t>Put inx", StringComparison.Ordinal);
        state = state.Select(put, paragraph.Length + 1).OnceWritten(w => w.Writing(string.Empty));
        Laid("the paragraph taken out again");

        state = state.MoveCaretTo(state.Document.ToString().IndexOf("Second", StringComparison.Ordinal) + "Second".Length).OnceWritten(w => w.Writing("y"));
        Laid("a letter typed once it is taken out");
    });

    [TestMethod]
    public void PagesPouredAgainFromWhereALetterLands_AreThePagesPouredFromNothing() => UiThread.Run(() =>
    {
        // Many pages: paragraphs of every length, headings kept with what follows them, and a long table whose heading row heads every page it runs onto.
        var body = new System.Text.StringBuilder();
        for (var paragraph = 0; paragraph < 90; paragraph++)
        {
            if (paragraph % 9 == 0) body.Append($"<w:p><w:pPr><w:keepNext/></w:pPr><w:r><w:t>Heading {paragraph}</w:t></w:r></w:p>");
            body.Append($"<w:p><w:r><w:t xml:space=\"preserve\">Paragraph {paragraph} {string.Concat(Enumerable.Repeat("words that wrap ", paragraph % 7 * 4))}end</w:t></w:r></w:p>");
        }

        body.Append("<w:tbl><w:tblGrid><w:gridCol w:w=\"4000\"/><w:gridCol w:w=\"4000\"/></w:tblGrid>");
        body.Append("<w:tr><w:trPr><w:tblHeader/></w:trPr><w:tc><w:p><w:r><w:t>Head one</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Head two</w:t></w:r></w:p></w:tc></w:tr>");
        for (var row = 0; row < 120; row++)
            body.Append($"<w:tr><w:tc><w:p><w:r><w:t>Cell {row}</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Beside {row}</w:t></w:r></w:p></w:tc></w:tr>");
        body.Append("</w:tbl><w:p><w:r><w:t>After the table</w:t></w:r></w:p>");

        var document = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                       + $"<w:document {Namespaces}><w:body>{body}"
                       + "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\"/></w:sectPr>"
                       + "</w:body></w:document>";

        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(document);
        engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        var typings = new (string What, string After, string Typed)[]
        {
            ("a paragraph grown by a line, every page after it poured on", "Paragraph 40 ", string.Concat(Enumerable.Repeat("more words ", 12))),
            ("a letter in a paragraph on a later page", "Paragraph 70", "x"),
            ("a letter in the heading kept with what follows", "Heading 45", "x"),
            ("a letter in a row of the long table", "Cell 60", "x"),
            ("a row grown by a line", "Cell 90", " " + string.Concat(Enumerable.Repeat("long cell text ", 20))),
        };

        foreach (var (what, after, typed) in typings)
        {
            state = state.MoveCaretTo(state.Document.IndexOf(after) + after.Length).OnceWritten(w => w.Writing(typed));
            Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false),
                 engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State), what);
        }

        // And taken back again, a letter at a time, so what grew shrinks.
        var grown = state.Document.IndexOf("Paragraph 40 ") + "Paragraph 40 ".Length;
        for (var letter = 0; letter < 30; letter++)
        {
            state = state.Select(grown, 1).OnceWritten(w => w.Writing(string.Empty));
            Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false),
                 engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State), $"letter {letter + 1} taken back from the grown paragraph");
        }
    });

    internal static void Same(Laid expected, Laid actual, string what)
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
