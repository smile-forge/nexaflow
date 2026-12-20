using Avalonia;

using Avalonia.Media;
using Avalonia.Media.Imaging;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Printing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Layout.Printing;

namespace Nexaflow.Tests.Visuals.Markdown.Printing;

/// <summary>
/// A document on paper: laid out as it is drawn, cut into sheets only where nothing is cut through — between lines, never
/// through a diagram, never just after a heading — what is too wide or too tall for a sheet drawn smaller on it and nothing
/// else with it, and every sheet painted in the light palette paper is printed in, whatever its surface is drawn in.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("markdown-paper")]
public class MarkdownPaperTests
{
    /// <summary>Markdown whose working over is counted (<see cref="_worked"/>).</summary>
    private const string Counted = "paper-counted";

    /// <summary>How many times content written in <see cref="Counted"/> has been worked over.</summary>
    private static int _worked;

    static MarkdownPaperTests() =>
        ContentLanguages.Register(ContentLanguages.Markdown with
        {
            Reads = static word => word == Counted,
            Stages = static (tree, show) => [.. ContentLanguages.Markdown.Stages(tree, show), new Counting()],
        });

    /// <summary>A stage that changes nothing and counts each time it runs.</summary>
    private sealed class Counting : IAstStage
    {
        public string Name => "paper:counting";

        public ContentNode Run(ContentNode tree)
        {
            Interlocked.Increment(ref _worked);
            return tree;
        }
    }

    private static readonly Size Room = new(300, 240);

    private const double Hair = 0.5;

    [TestMethod]
    public void TheSheetsMeet_FromTheTopOfTheDocumentToItsFoot() => UiThread.Run(() =>
    {
        var laid = Laid(Prose(40));
        var pages = PaperPages.Cut(laid, new LayoutSize(Room.Width, Room.Height));
        var bands = pages.SelectMany(page => page.Bands).ToList();

        Assert.IsTrue(pages.Count > 2, $"forty paragraphs on sheets {Room.Height} tall take more than two of them, not {pages.Count}");
        Assert.AreEqual(0, bands[0].Top);

        for (var at = 1; at < bands.Count; at++)
            Assert.AreEqual(bands[at - 1].Bottom, bands[at].Top, $"band {at + 1} starts where band {at} ends");

        Assert.IsTrue(pages[^1].Bottom >= Words(laid).Max(line => line.Bottom) - Hair, "the last sheet holds the last line");
        Assert.IsTrue(pages.All(page => page.Drawn <= Room.Height + Hair), "no sheet holds more than it has room for");
        Assert.IsTrue(bands.All(band => band.Scale == 1), "and prose is drawn at its size");
    });

    [TestMethod]
    public void ASheetEndsBetweenTwoLines_NeverThroughOne() => UiThread.Run(() =>
    {
        var laid = Laid(Prose(30) + "```csharp\n" + string.Join("\n", Enumerable.Range(0, 40).Select(n => $"var line{n} = {n};")) + "\n```\n");

        foreach (var height in new[] { 120.0, 173, 240, 301 })
        {
            var pages = PaperPages.Cut(laid, new LayoutSize(Room.Width, height));

            foreach (var line in Words(laid))
                Assert.IsFalse(Cuts(pages, line), $"on sheets {height} tall, the line at {line} is cut");
        }
    });

    [TestMethod]
    public void WhatAnotherLanguageDrew_GoesOnOneSheetWhole() => UiThread.Run(() =>
    {
        var laid = Laid(Prose(6) + "```mermaid\nflowchart TD\n  A --> B\n  B --> C\n```\n\n" + Prose(6));
        var diagram = Drawn(laid, "Diagram");

        foreach (var height in Enumerable.Range(0, 12).Select(step => 270.0 + (step * 9)))
        {
            var pages = PaperPages.Cut(laid, new LayoutSize(Room.Width, height));

            Assert.IsFalse(Cuts(pages, diagram), $"on sheets {height} tall, the diagram at {diagram} is cut");
            Assert.AreEqual(1.0, Holding(pages, diagram).Scale, "a diagram that fits a sheet is drawn at its size");
        }
    });

    [TestMethod]
    public void NoSheetEndsOnAHeading() => UiThread.Run(() =>
    {
        var laid = Laid(string.Concat(Enumerable.Range(0, 12).Select(n => $"## Section {n}\n\n{Paragraph}\n\n")));
        var lines = Words(laid).ToList();
        var headings = HeadingLines(laid).ToHashSet();

        Assert.IsTrue(headings.Count >= 12, "every section has its heading");

        foreach (var height in Enumerable.Range(0, 30).Select(step => 140.0 + (step * 7)))
        {
            var pages = PaperPages.Cut(laid, new LayoutSize(Room.Width, height));

            foreach (var page in pages.Take(pages.Count - 1))
            {
                var last = lines.Where(line => line.Bottom <= page.Bottom + Hair).MaxBy(line => line.Bottom);

                Assert.IsFalse(headings.Contains(last), $"on sheets {height} tall, the sheet ending at {page.Bottom} ends on a heading");
            }
        }
    });

    [TestMethod]
    public void OneThingTallerThanASheet_IsDrawnSmallerOnASheetOfItsOwn() => UiThread.Run(() =>
    {
        var flow = "```mermaid\nflowchart TD\n" + string.Join("\n", Enumerable.Range(0, 20).Select(n => $"  N{n} --> N{n + 1}")) + "\n```\n\n";
        var laid = Laid(Prose(2) + flow + Prose(2));
        var diagram = Drawn(laid, "Diagram");
        var pages = PaperPages.Cut(laid, new LayoutSize(Room.Width, Room.Height));
        var holding = Holding(pages, diagram);
        var sheet = pages.Single(page => page.Bands.Contains(holding));

        Assert.IsTrue(diagram.Height > Room.Height, "the diagram is taller than a sheet");
        Assert.IsTrue(holding.Scale < 1, "so it is drawn smaller");
        Assert.IsTrue(sheet.Drawn <= Room.Height + Hair, "small enough to go on a sheet");
        Assert.IsFalse(Words(laid).Where(line => !diagram.Contains(line)).Any(line => sheet.Top <= line.Top + Hair && line.Bottom <= sheet.Bottom + Hair),
                       "which it has to itself");
        Assert.IsTrue(pages.SelectMany(page => page.Bands).Where(band => band != holding).All(band => band.Scale == 1),
                      "and nothing else is drawn smaller for it");
    });

    [TestMethod]
    public void WhatIsWiderThanASheet_IsDrawnSmallerToFitIt_AndTheLinesRoundItAreNot() => UiThread.Run(() =>
    {
        var columns = Enumerable.Range(0, 30).ToList();
        var table = "| " + string.Join(" | ", columns.Select(n => $"column{n}")) + " |\n|" + string.Concat(columns.Select(_ => "---|")) + "\n| "
                  + string.Join(" | ", columns.Select(n => $"v{n}")) + " |\n";
        var laid = Laid(Prose(2) + table + "\n" + Prose(4));
        var pages = PaperPages.Cut(laid, new LayoutSize(Room.Width, Room.Height));
        var wide = Words(laid).Where(line => line.Right > Room.Width).ToList();

        Assert.IsTrue(wide.Count > 0, "the table is wider than a sheet");
        Assert.AreEqual(1, wide.Select(line => Holding(pages, line).Scale).Distinct().Count(), "the table is drawn at one size, its columns under each other");

        foreach (var line in Words(laid))
        {
            var band = Holding(pages, line);

            if (wide.Contains(line)) Assert.IsTrue(line.Right * band.Scale <= Room.Width + Hair, $"the table's line at {line} is drawn small enough to fit");
            else if (wide.All(cell => line.Bottom <= cell.Top + Hair || line.Top >= cell.Bottom - Hair) && line.Right <= Room.Width)
                Assert.AreEqual(1.0, band.Scale, $"the line at {line}, outside the table, is drawn at its size");
        }
    });

    [TestMethod]
    public void APageTheContentHasOfItsOwn_IsASheetOfItsOwn_AndWhatFlowsRoundItIsCutAsEver() => UiThread.Run(() =>
    {
        var medium = AvaloniaMedium.OnThisThread;
        var build = new LayoutBuilder(medium);
        build.Open("Document");
        Line(build, 0);

        build.Open("Page", at: new LayoutPoint(8, 40));
        build.PageOn(new LayoutRect(0, 0, 200, 100));
        build.Draw(new WashMark(new LayoutRect(0, 0, 200, 100), medium.Ink(LayoutColors.Black)));
        Line(build, 30);
        build.Close();

        Line(build, 160);
        build.Close();

        var pages = PaperPages.Cut(new Laid(build.Seal(), Room.Width, 180, []), new LayoutSize(Room.Width, Room.Height));

        Assert.AreEqual(3, pages.Count, "what flows before the page, the page, and what flows after it");
        Assert.IsNull(pages[0].Page);
        Assert.AreEqual(new LayoutRect(8, 40, 200, 100), pages[1].Page, "the page is its paper, where it stands, whatever is drawn on it");
        Assert.IsNull(pages[2].Page);
        Assert.AreEqual(40, pages[0].Bottom, Hair, "what flows before it reaches up to it");
        Assert.AreEqual(140, pages[2].Top, Hair, "and what flows after it starts where it ends");
    });

    [TestMethod]
    public void LaidForASheetOfAnotherSize_NothingIsWorkedOverAgain_AndItIsOnlyLaidAgain() => UiThread.Run(() =>
    {
        var print = new ContentPrint("Notes", ContentDocument.Of(Prose(12)), AvaloniaStyles.Light, language: Counted);
        var narrow = print.Lay(new LayoutSize(400, 500), AvaloniaMedium.OnThisThread);
        var worked = Interlocked.CompareExchange(ref _worked, 0, 0);
        var wide = print.Lay(new LayoutSize(800, 500), AvaloniaMedium.OnThisThread);

        Assert.IsTrue(worked > 0, "it is worked over to be laid");
        Assert.AreEqual(worked, Interlocked.CompareExchange(ref _worked, 0, 0), "laid for a sheet of another size, nothing is worked over again");
        Assert.IsTrue(wide.Count < narrow.Count, $"and it is laid again for the wider sheet, onto fewer of them: {wide.Count}, not {narrow.Count}");
    });

    [TestMethod]
    public void NothingWritten_IsOneBlankSheet() => UiThread.Run(() =>
    {
        using var sheets = Paper(string.Empty, new LayoutSize(816, 1056));

        Assert.AreEqual(1, sheets.Count);
        Assert.IsNotNull(Sheet(sheets, 0));
    });

    [TestMethod]
    public void EverySheetIsPaintedAtTheSizeOfTheSheet_TheDocumentInsideItsMargins() => UiThread.Run(() =>
    {
        var sheet = new LayoutSize(Room.Width + (2 * ContentPrint.Margin), Room.Height + (2 * ContentPrint.Margin));
        var inside = new Rect(new Point(ContentPrint.Margin, ContentPrint.Margin), Room);
        using var sheets = Paper(Prose(20), sheet);

        Assert.AreEqual(new LayoutSize(Room.Width, Room.Height), ContentPrint.Room(sheet));

        for (var at = 0; at < sheets.Count; at++)
        {
            using var page = Painted(sheets, at, sheet);

            Assert.AreEqual(new PixelSize((int)Math.Ceiling(sheet.Width), (int)Math.Ceiling(sheet.Height)), page.PixelSize);
            Assert.IsTrue(Colours(page, inside).Any(colour => colour.A > 0), $"sheet {at + 1} has the document on it");
            Assert.IsTrue(Colours(page, new Rect(0, 0, sheet.Width, ContentPrint.Margin)).All(colour => colour.A == 0),
                          $"and nothing of it is printed in sheet {at + 1}'s top margin: each band shows its own stretch of the page and no more");
        }
    });

    [TestMethod]
    public void ASurfacePrintsOnWhitePaper_WhateverItIsDrawnIn() => VisualsSession.OnUi(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Palette = AvaloniaStyles.Dark, Document = new EditedDocument(Prose(3)) };
        var sheet = new LayoutSize(Room.Width + (2 * ContentPrint.Margin), Room.Height + (2 * ContentPrint.Margin));
        using var sheets = surface.Printable("Notes").Lay(sheet, AvaloniaMedium.OnThisThread);
        using var printed = Painted(sheets, 0, sheet);
        var ink = Colours(printed, new Rect(0, 0, sheet.Width, sheet.Height)).Where(colour => colour.A > 200).ToList();

        Assert.IsTrue(ink.Count > 0, "the sheet has words on it");
        Assert.IsTrue(ink.Average(colour => (colour.R + colour.G + colour.B) / 3.0) < 128, "and they are dark, as words on white paper are");
    });

    // ── The document, and what is on it ─────────────────────────────────────

    private const string Paragraph =
        "A paragraph long enough to wrap onto several lines at the width of the sheet it is printed on, so that a sheet can end between two of them.";

    private static string Prose(int paragraphs) => string.Concat(Enumerable.Range(0, paragraphs).Select(n => $"Paragraph {n}: {Paragraph}\n\n"));

    private static Laid Laid(string markdown) =>
        new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage).Lay(ContentDocument.Of(markdown), AvaloniaStyles.Light, Room.Width, readOnly: true);

    /// <summary>A line of words laid <paramref name="down"/> from the top of what is open in <paramref name="build"/>.</summary>
    private static void Line(LayoutBuilder build, double down)
    {
        var style = AvaloniaStyles.Light;
        build.Open("Line", at: new LayoutPoint(0, down));
        build.Draw(new TextMark(build.Medium.Shape("Some words", style.Face(style.TextFont), style.TextSize, style.Text), default, style.Text));
        build.Close();
    }

    /// <summary>Every line of words, where it is on the page.</summary>
    private static IEnumerable<LayoutRect> Words(Laid laid) =>
        laid.Root.Placed().Where(placed => placed.Piece.Words is not null && !placed.Where.IsEmpty).Select(placed => placed.Where);

    /// <summary>The lines of words drawn from a heading.</summary>
    private static IEnumerable<LayoutRect> HeadingLines(Laid laid) =>
        laid.Root.Placed()
            .Where(placed => placed.Piece.Words is not null && placed.Piece.Naming() is ContentPart part
                             && (part.Kind == MarkdownKinds.Heading || part.Ancestors().Any(holder => holder.Kind == MarkdownKinds.Heading)))
            .Select(placed => placed.Where);

    /// <summary>Where the one piece of <paramref name="kind"/> is drawn.</summary>
    private static LayoutRect Drawn(Laid laid, string kind) => laid.Root.Placed().Single(placed => placed.Piece.Kind == kind).Where;

    /// <summary>Whether any band starts part-way through <paramref name="drawn"/>.</summary>
    private static bool Cuts(IReadOnlyList<PaperPage> pages, LayoutRect drawn) =>
        pages.SelectMany(page => page.Bands).Any(band => band.Top > drawn.Top + Hair && band.Top < drawn.Bottom - Hair);

    /// <summary>The band that holds all of <paramref name="drawn"/>.</summary>
    private static PaperBand Holding(IReadOnlyList<PaperPage> pages, LayoutRect drawn) =>
        pages.SelectMany(page => page.Bands).Single(band => band.Top <= drawn.Top + Hair && drawn.Bottom <= band.Bottom + Hair);

    // ── What a sheet is painted with ─────────────────────────────────────────

    /// <summary><paramref name="markdown"/> on sheets whose printable area is <paramref name="sheet"/>.</summary>
    private static IPrintedSheets Paper(string markdown, LayoutSize sheet) =>
        new ContentPrint("Notes", ContentDocument.Of(markdown), AvaloniaStyles.Light, ContentLanguages.MarkdownLanguage).Lay(sheet, AvaloniaMedium.OnThisThread);

    /// <summary>Sheet <paramref name="at"/> of <paramref name="sheets"/>, laid — waited for here, as the printer waits for each.</summary>
    private static LayoutPiece Sheet(IPrintedSheets sheets, int at) => sheets.SheetAsync(at, CancellationToken.None).AsTask().GetAwaiter().GetResult();

    /// <summary>Sheet <paramref name="at"/> of <paramref name="sheets"/> painted as it is printed: the sheet's whole <paramref name="area"/>, by the painter the screen is painted by.</summary>
    private static RenderTargetBitmap Painted(IPrintedSheets sheets, int at, LayoutSize area)
    {
        var sheet = Sheet(sheets, at);
        return AvaloniaHandles.Drawn((int)Math.Ceiling(area.Width), (int)Math.Ceiling(area.Height),
                                     dc => AvaloniaPainter.Paint(dc, sheet, sheets.Ink.Brush(), new LayoutRect(0, 0, area.Width, area.Height)));
    }

    private static List<Color> Colours(Bitmap page, Rect within)
    {
        var pixels = page.Bgra(premultiplied: false);
        var (width, height) = (page.PixelSize.Width, page.PixelSize.Height);
        var colours = new List<Color>();

        for (var y = (int)within.Top; y < Math.Min(height, (int)Math.Ceiling(within.Bottom)); y++)
            for (var x = (int)within.Left; x < Math.Min(width, (int)Math.Ceiling(within.Right)); x++)
            {
                var at = (y * width * 4) + (x * 4);
                colours.Add(Color.FromArgb(pixels[at + 3], pixels[at + 2], pixels[at + 1], pixels[at]));
            }

        return colours;
    }
}
