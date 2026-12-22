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
/// Where a table's rows, rules and words fall on the page, in the page's whole pixels, as Word draws them on screen: the figures are read off pictures of
/// Word's own window. A row is as tall as what it holds and the rule along its top, its words counted from the pixel that rule starts on; a table set
/// for a version before 2013 hangs its first cell's margin before the text, and is as much wider.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("docx-pages")]
public class DocxTableRowsTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>A border of a table or a cell: which side, and how thick in eighths of a point.</summary>
    private static string Border(string side, int size, string style = "single") => $"<w:{side} w:val=\"{style}\" w:sz=\"{size}\" w:space=\"0\" w:color=\"000000\"/>";

    /// <summary>Borders of <paramref name="size"/> eighths of a point round a table and between its cells.</summary>
    private static string Gridded(int size) =>
        "<w:tblBorders>" + string.Concat(new[] { "top", "left", "bottom", "right", "insideH", "insideV" }.Select(side => Border(side, size))) + "</w:tblBorders>";

    private static string Paragraph(string words) =>
        $"<w:p><w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:r><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/><w:sz w:val=\"22\"/></w:rPr><w:t>{words}</w:t></w:r></w:p>";

    private static string Cell(string holds, string look = "") => $"<w:tc><w:tcPr><w:tcW w:w=\"3000\" w:type=\"dxa\"/>{look}</w:tcPr>{holds}</w:tc>";

    private static string Row(string cells, string look = "") => $"<w:tr><w:trPr>{look}</w:trPr>{cells}</w:tr>";

    /// <summary>A table of <paramref name="columns"/> columns, 3000 twentieths of a point each, set as <paramref name="look"/> says.</summary>
    private static string Table(string look, string rows, int columns = 1) =>
        $"<w:tbl><w:tblPr>{look}</w:tblPr><w:tblGrid>{string.Concat(Enumerable.Repeat("<w:gridCol w:w=\"3000\"/>", columns))}</w:tblGrid>{rows}</w:tbl>";

    /// <summary>The first page <paramref name="body"/> is laid on, in a document set for version <paramref name="mode"/>, its top margin <paramref name="margin"/> twips.</summary>
    private static LayoutPiece Page(string body, int mode = 15, int margin = 1440)
    {
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + $"<Relationship Id=\"rId1\" Type=\"{Relationships}/settings\" Target=\"settings.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/settings.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:settings xmlns:w=\"{W}\"><w:compat><w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"{mode}\"/></w:compat></w:settings>"
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body>{body}<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/>"
            + $"<w:pgMar w:top=\"{margin}\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        return laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
    }

    /// <summary>The page's row of pixels each line reading <paramref name="words"/> stands on its baseline at.</summary>
    private static List<double> Baselines(LayoutPiece page, string words = "HHHH") =>
        [.. page.SelfAndDescendants().Where(piece => piece.Words?.Glyphs.Text == words)
                .Select(piece => System.Math.Floor(piece.Bounds.Y + piece.Words!.Glyphs.Baseline - page.Bounds.Y + 0.5))];

    /// <summary>Every rule the page's tables draw, where it stands on the page.</summary>
    private static List<LayoutRect> Rules(LayoutPiece page) =>
        [.. from piece in page.SelfAndDescendants().ToList()
            where piece.Kind == DocxPieceKinds.Cell
            from mark in piece.Marks.ToArray().OfType<GeometryMark>()
            select new LayoutRect(mark.Shape.Bounds.X + piece.Anchor.X - page.Bounds.X, mark.Shape.Bounds.Y + piece.Anchor.Y - page.Bounds.Y, mark.Shape.Bounds.Width, mark.Shape.Bounds.Height)];

    /// <summary>The first pixel of each rule running across, down the page, each once.</summary>
    private static List<double> Across(LayoutPiece page) => [.. Rules(page).Where(rule => rule.Width > rule.Height).Select(rule => System.Math.Round(rule.Y, 3)).Distinct().Order()];

    /// <summary>The first pixel of each rule running down, across the page, each once.</summary>
    private static List<double> Down(LayoutPiece page) => [.. Rules(page).Where(rule => rule.Height > rule.Width).Select(rule => System.Math.Round(rule.X, 3)).Distinct().Order()];

    [TestMethod]
    [DataRow(1440, new double[] { 96, 115, 133, 152, 170 }, new double[] { 130, 167, 185 }, DisplayName = "from a whole pixel")]
    [DataRow(1417, new double[] { 94, 113, 131, 150, 168 }, new double[] { 128, 146, 165 }, DisplayName = "from part-way through one")]
    public void ATablesRowsAndTheirWords_FallOnThePixelsWordDrawsThemOn(int margin, double[] rules, double[] rows) => UiThread.Run(() =>
    {
        var page = Page(Table(Gridded(4), string.Concat(Enumerable.Repeat(Row(Cell(Paragraph("HHHH"))), 6))), margin: margin);

        CollectionAssert.AreEqual(rules, Across(page).Take(5).ToList(), "each row's rule");
        CollectionAssert.IsSubsetOf(rows, Baselines(page), "the rows' words");
        Assert.IsTrue(Rules(page).All(rule => rule == new LayoutRect(System.Math.Round(rule.X), System.Math.Round(rule.Y), System.Math.Round(rule.Width), System.Math.Round(rule.Height))
                                              || Close(rule)), "every rule covers whole pixels, and no part of another");

        static bool Close(LayoutRect rule) =>
            new[] { rule.X, rule.Y, rule.Width, rule.Height }.All(length => System.Math.Abs(length - System.Math.Round(length)) < 0.001);
    });

    [TestMethod]
    [DataRow(14, new double[] { 88, 288 }, DisplayName = "for a version before 2013, its margin hangs before the text")]
    [DataRow(15, new double[] { 95, 295 }, DisplayName = "for a later one, its border starts at the text")]
    public void WhereATableStartsAcross_TurnsOnTheVersionTheDocumentIsSetFor(int mode, double[] rules) => UiThread.Run(() =>
        CollectionAssert.AreEqual(rules, Down(Page(Table(Gridded(4), Row(Cell(Paragraph("HHHH")))), mode))));

    [TestMethod]
    public void ATableStandingInACell_DoesNotHangOutOfIt() => UiThread.Run(() =>
    {
        var inner = Table(Gridded(4), Row(Cell(Paragraph("HHHH"))));
        var page = Page(Table(string.Empty, Row(Cell(inner + Paragraph("outer")))), mode: 12);

        var words = page.SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text == "outer").Bounds.X - page.Bounds.X;
        Assert.AreEqual(words - 1, Down(page)[0], 0.5, "its border stands where the cell's own words start");
    });

    [TestMethod]
    public void ATableAskingForAShareOfTheRoom_IsMeasuredWithTheMarginsHangingOutOfIt() => UiThread.Run(() =>
    {
        // Six tenths of the text's 624 pixels, and of the 14.4 its cells' margins hang by.
        var look = "<w:tblW w:w=\"3000\" w:type=\"pct\"/>" + Gridded(4);
        var (before, later) = (Down(Page(Table(look, Row(Cell(Paragraph("HHHH")))), mode: 14)), Down(Page(Table(look, Row(Cell(Paragraph("HHHH")))), mode: 15)));

        Assert.AreEqual((624 + 14.4) * 0.6, before[^1] - before[0], 1);
        Assert.AreEqual(624 * 0.6, later[^1] - later[0], 1);
    });

    [TestMethod]
    [DataRow("atLeast", 104, DisplayName = "at least so tall, and its rule besides")]
    [DataRow("exact", 96, DisplayName = "exactly so tall, its rule in that")]
    public void ARowsWrittenHeight_TakesInItsRule_OnlyWhereItIsExact(string rule, int apart) => UiThread.Run(() =>
    {
        // An inch tall, under a border of six points: eight pixels.
        var rows = string.Concat(Enumerable.Repeat(Row(Cell(Paragraph("HHHH")), $"<w:trHeight w:val=\"1440\" w:hRule=\"{rule}\"/>"), 3));
        var across = Across(Page(Table(Gridded(48), rows)));

        Assert.AreEqual(apart, across[1] - across[0]);
        Assert.AreEqual(apart, across[2] - across[1]);
    });

    [TestMethod]
    [DataRow("atLeast", 96 + 20, DisplayName = "at least so tall between its cells' margins")]
    [DataRow("exact", 96, DisplayName = "exactly so tall, its cells' margins in that")]
    public void ARowsWrittenHeight_TakesInItsCellsMargins_OnlyWhereItIsExact(string rule, int apart) => UiThread.Run(() =>
    {
        // An inch tall, its cells' words ten pixels in from the top and the bottom.
        var margins = "<w:tblCellMar><w:top w:w=\"150\" w:type=\"dxa\"/><w:bottom w:w=\"150\" w:type=\"dxa\"/></w:tblCellMar>";
        double Words(string look)
        {
            var rows = Row(Cell(Paragraph("HHHH")), $"<w:trHeight w:val=\"1440\" w:hRule=\"{rule}\"/>") + Row(Cell(Paragraph("HHHH")));
            var lines = Baselines(Page(Table(look, rows)));
            return lines[1] - lines[0];
        }

        Assert.AreEqual(apart, Words(margins));
    });

    [TestMethod]
    public void WhatFollowsATable_StandsBelowTheRuleAlongItsFoot() => UiThread.Run(() =>
    {
        double After(int foot) => Baselines(Page(Table($"<w:tblBorders>{Border("bottom", foot)}</w:tblBorders>", Row(Cell(Paragraph("in")))) + Paragraph("HHHH")))[0];

        Assert.AreEqual(8 - 4, After(48) - After(24), "a rule six points thick against one of three");
    });

    [TestMethod]
    public void ABorderOfSeveralRules_IsDrawnAsThickAsItsStyleHasThem() => UiThread.Run(() =>
    {
        // A large gap as wide as the border says, between a rule of a point and a half and one of three quarters.
        var rules = Rules(Page(Table($"<w:tblBorders>{Border("top", 24, "thinThickLargeGap")}</w:tblBorders>", Row(Cell(Paragraph("HHHH")))))).OrderBy(rule => rule.Y).ToList();

        CollectionAssert.AreEqual(new double[] { 96, 102 }, rules.Select(rule => System.Math.Round(rule.Y, 3)).ToList());
        CollectionAssert.AreEqual(new double[] { 2, 1 }, rules.Select(rule => System.Math.Round(rule.Height, 3)).ToList());
    });
}
