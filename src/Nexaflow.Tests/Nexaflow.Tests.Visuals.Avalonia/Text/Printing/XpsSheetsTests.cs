using System.Globalization;
using System.IO.Compression;

using System.Xml.Linq;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Printing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Printing;

/// <summary>
/// What a surface prints, written as the XPS document the spooler is handed: a page for every sheet laid, each the size of the sheet,
/// its words written as glyphs rather than a picture of them.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class XpsSheetsTests
{
    /// <summary>A4 at 96 DIPs to the inch, with a printable area a quarter of an inch in from each edge.</summary>
    private static readonly PrintedPage A4 = new(new LayoutSize(793.7, 1122.5), new LayoutRect(24, 24, 745.7, 1074.5));

    [TestMethod]
    public void EverySheetLaid_IsAPageOfTheDocument_WrittenInVectors() => AvaloniaSession.Run(async () =>
    {
        var paragraphs = string.Join("\n\n", Enumerable.Range(1, 120).Select(at => $"Paragraph {at} has words enough to fill a line or two of a sheet."));
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Document = new EditedDocument(paragraphs) };
        var window = Themed.Window(surface);
        window.Show();
        Themed.Settle(window);

        try
        {
            using var sheets = surface.Printable("Notes").Lay(A4.Printable.Size, AvaloniaMedium.OnThisThread);
            Assert.IsGreaterThan(1, sheets.Count, "a hundred and twenty paragraphs fill more than one sheet");

            using var written = new MemoryStream();
            await XpsSheets.WriteAsync(sheets, A4, 600, written, CancellationToken.None);

            written.Position = 0;
            using var package = new ZipArchive(written, ZipArchiveMode.Read);
            var pages = package.Entries.Where(entry => entry.FullName.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase)).ToList();

            Assert.HasCount(sheets.Count, pages, "a page for every sheet");

            using var first = new StreamReader(pages.OrderBy(page => page.FullName, StringComparer.Ordinal).First().Open());
            var page = await first.ReadToEndAsync();
            StringAssert.Contains(page, "<Glyphs", "words are written as glyphs");
            StringAssert.Contains(page, "Width=\"793.7\"", "the page is as wide as the sheet, in XPS's ninety-sixths of an inch");

            // The first words stand inside the printable area and its margin — a quarter of an inch and half an inch in, 54 points — on a
            // page whose content is drawn in points and scaled to the page's units.
            var glyphs = XDocument.Parse(page).Descendants().First(element => element.Name.LocalName == "Glyphs");
            var (x, _) = OnPage(glyphs);

            Assert.AreEqual(A4.Printable.X + ContentPrint.Margin, x, 0.5, "the words start where the printable area and its margin put them");
            return true;
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Where a glyph run's origin stands on its page, in the page's units: its own transform and every canvas round it applied.</summary>
    private static (double X, double Y) OnPage(XElement glyphs)
    {
        double Number(XElement element, string name) => double.Parse(element.Attribute(name)?.Value ?? "0", CultureInfo.InvariantCulture);

        var (x, y) = (Number(glyphs, "OriginX"), Number(glyphs, "OriginY"));

        for (var element = glyphs; element is not null; element = element.Parent)
        {
            if (element.Attribute("RenderTransform")?.Value is not { } said || said.StartsWith('{')) continue;

            var m = said.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
            (x, y) = ((x * m[0]) + (y * m[2]) + m[4], (x * m[1]) + (y * m[3]) + m[5]);
        }

        return (x, y);
    }
}
