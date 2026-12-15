using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>A table not fixed in its widths fits its columns to what they hold, as Word does: none narrower than its longest word.</summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxTableFitTests
{
    [TestMethod]
    public void ATableWhoseGridIsNarrowerThanItsWords_WidensItsColumnsToThem_UnlessItsWidthsAreFixed() => UiThread.Run(() =>
    {
        static string Table(string properties) =>
            $"<w:tbl><w:tblPr>{properties}</w:tblPr><w:tblGrid><w:gridCol w:w=\"100\"/><w:gridCol w:w=\"100\"/></w:tblGrid>"
            + "<w:tr><w:tc><w:p><w:r><w:t>north</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>south</w:t></w:r></w:p></w:tc></w:tr></w:tbl>";

        var fitted = Drawn(Table(""));
        var fixedWidths = Drawn(Table("<w:tblLayout w:type=\"fixed\"/>"));

        CollectionAssert.IsSubsetOf(new[] { "north", "south" }, fitted, "each word stands whole in a column widened to it");
        CollectionAssert.DoesNotContain(fixedWidths, "north", "a table fixed in its widths keeps them, and its words break to fit");
    });

    /// <summary>What <paramref name="body"/> draws as words, piece by piece.</summary>
    private static string[] Drawn(string body)
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + body + "</w:body></w:document>";
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);
        return [.. laid.Tree.Root.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text.Trim())];
    }
}
