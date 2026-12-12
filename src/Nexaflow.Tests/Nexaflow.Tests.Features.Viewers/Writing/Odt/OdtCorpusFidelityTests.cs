using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media;

using Nexaflow.Features.Pdf;
using Nexaflow.Features.Pdf.Search;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Features.Pdf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Nexaflow.Tests.Features.Writing.Odt;

/// <summary>
/// Every OpenDocument text of a corpus read, laid into its pages as the Writing page lays it, and its first page held against the same
/// page as LibreOffice drew it.
/// <para>
/// Two renderers of a flowing format agree on what a page says long before they agree on its pixels — faces, hinting and a line broken a
/// word sooner all move ink — so a first page is held two ways. <em>Its words</em>: the words LibreOffice set on its first page (read
/// from the PDF it wrote) against the words ours sets on its first — how many of theirs ours has there (<c>recall</c>), how many of ours
/// they have (<c>precision</c>) — and how many of theirs ours draws anywhere in the document (<c>anywhere</c>), which tells a page that
/// breaks elsewhere from content not drawn at all. <em>Its look</em>: both pictures cut into <see cref="Cell"/>-pixel cells, each the
/// ink it holds, softened a cell either way, and the share of ink they hold in common (<c>similarity</c>), with how far apart the inked
/// area of each page starts (<c>dx</c>, <c>dy</c>, millimetres) — margins and indents a pixel comparison would bury in its letters.
/// </para>
/// <para>
/// Everything it writes goes beside the corpus in <c>odt-fidelity\</c>: <c>documents.csv</c>, every document's measures;
/// <c>pages\</c>, every first page, ours beside theirs; <c>summary.txt</c>, their distribution and the documents furthest off; and
/// <c>index.html</c>, the worst first pages to look at.
/// </para>
/// <para>
/// Opt-in, local and long: <c>NEXAFLOW_ODT_CORPUS</c> names the corpus — <c>documents\odt\</c> beside LibreOffice's renders in
/// <c>renders\libreoffice\odt\</c> as <c>&lt;id&gt;.p1.png</c> and <c>&lt;id&gt;.p1.pdf</c>. <c>NEXAFLOW_ODT_CORPUS_ONLY</c> names the
/// documents to take, by id, comma-separated; <c>NEXAFLOW_ODT_CORPUS_LIMIT</c> takes only that many. It fails only when reading or
/// laying a document throws.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("opt-in fidelity sweep over an external corpus of OpenDocument text")]
public class OdtCorpusFidelityTests
{
    /// <summary>The resolution LibreOffice's pages were drawn at, and ours are.</summary>
    private const double Dpi = 150;

    /// <summary>The side of the square the look of a page is measured in, in pixels.</summary>
    private const int Cell = 8;

    /// <summary>How many cells in from the sheet's edge its look is measured from.</summary>
    private const int Edge = 2;

    /// <summary>Less ink than this many cells' worth, and a page counts as blank.</summary>
    private const double Blank = 2;

    /// <summary>How long one document may take to be read, laid and drawn before it is given up on.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(90);

    /// <summary>How many first pages the review page shows, for each of the ways it orders them.</summary>
    private const int Reviewed = 60;

    /// <summary>A sheet's size where LibreOffice drew nothing to take one from: A4.</summary>
    private static readonly LayoutSize A4 = new(210 / 25.4 * 96, 297 / 25.4 * 96);

    private static readonly Regex Word = new(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

    /// <summary>How near, in device-independent pixels, one run's letters must start to where the last ended for both to be one word.</summary>
    private const double Touching = 0.75;

    /// <summary>How far apart, as a share of their size, two letters of the PDF may stand and still be one word: less than a space.</summary>
    private const double LetterGap = 0.15;

    private const string Header = "id,status,ms,sheets,their_words,our_words,recall,precision,anywhere,similarity,dx_mm,dy_mm,notes";

    [TestMethod]
    public void EveryDocument_IsLaidAndItsFirstPageHeldAgainstLibreOffice()
    {
        if (Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS") is not { Length: > 0 } corpus)
        {
            Assert.Inconclusive("Set NEXAFLOW_ODT_CORPUS to a corpus holding documents\\odt and renders\\libreoffice\\odt to run this sweep.");
            return;
        }

        var documents = Path.Combine(corpus, "documents", "odt");
        var renders = Path.Combine(corpus, "renders", "libreoffice", "odt");
        var work = Directory.CreateDirectory(Path.Combine(corpus, "odt-fidelity")).FullName;
        var pages = Directory.CreateDirectory(Path.Combine(work, "pages")).FullName;

        var files = Directory.EnumerateFiles(documents, "*.odt").Order(StringComparer.Ordinal).ToList();
        if (Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS_ONLY") is { Length: > 0 } only)
        {
            var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            files = [.. files.Where(file => ids.Contains(Path.GetFileNameWithoutExtension(file)))];
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS_LIMIT"), out var limit) && limit > 0) files = [.. files.Take(limit)];

        var held = new ConcurrentBag<Held>();
        var escaped = new ConcurrentQueue<string>();
        var clock = Stopwatch.StartNew();

        // The largest first, so the run does not end on one long document while every other core is idle.
        Parallel.ForEach(Partitioner.Create(files.OrderByDescending(static file => new FileInfo(file).Length), EnumerablePartitionerOptions.NoBuffering),
                         new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) },
                         file => held.Add(Document(file, renders, pages, escaped)));

        var all = held.OrderBy(static row => row.Id, StringComparer.Ordinal).ToList();
        File.WriteAllLines(Path.Combine(work, "documents.csv"), [Header, .. all.Select(static row => row.Csv())]);
        File.WriteAllText(Path.Combine(work, "summary.txt"), Summary(all, clock.Elapsed));
        File.WriteAllText(Path.Combine(work, "index.html"), Review(all));

        if (!escaped.IsEmpty)
            Assert.Fail($"{escaped.Count} document(s) threw while we read or laid them. {Path.Combine(work, "summary.txt")}\n" + string.Join('\n', escaped.Take(10)));
    }

    // ── One document ────────────────────────────────────────────────────────

    /// <summary>How one document fared.</summary>
    private sealed record Held(string Id, string Status, long Ms, int Sheets = 0, int TheirWords = 0, int OurWords = 0, double? Recall = null,
                               double? Precision = null, double? Anywhere = null, double? Similarity = null, double? Dx = null, double? Dy = null,
                               string Notes = "")
    {
        public bool Measured => this.Recall is not null || this.Similarity is not null;

        public string Csv() => string.Join(',', this.Id, this.Status, this.Ms, this.Sheets, this.TheirWords, this.OurWords, F(this.Recall), F(this.Precision),
                                           F(this.Anywhere), F(this.Similarity), F(this.Dx), F(this.Dy), Clean(this.Notes));
    }

    /// <summary>What laying a document came to: its sheets, the words of its first and of all of them, and its first page drawn.</summary>
    private sealed record Ours(int Sheets, List<string> First, List<string> All, SKBitmap? Page);

    private static Held Document(string file, string renders, string pages, ConcurrentQueue<string> escaped)
    {
        var id = Path.GetFileNameWithoutExtension(file);
        var picture = Path.Combine(renders, id + ".p1.png");
        var pdf = Path.Combine(renders, id + ".p1.pdf");
        var clock = Stopwatch.StartNew();

        byte[] bytes;
        string? text;
        PackagePictures pictures;
        try
        {
            bytes = File.ReadAllBytes(file);
            text = OdtPackage.Read(bytes);
            pictures = PackagePictures.Of(bytes);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException)
        {
            return new Held(id, "unreadable", clock.ElapsedMilliseconds, Notes: Referenced(picture) + ex.Message);
        }

        if (text is null) return new Held(id, "not text", clock.ElapsedMilliseconds, Notes: Referenced(picture));

        SKBitmap? theirs = File.Exists(picture) ? SkiaPictures.Decoded(File.ReadAllBytes(picture)) : null;
        var area = theirs is null ? A4 : new LayoutSize(theirs.Width / Dpi * 96, theirs.Height / Dpi * 96);

        var laying = Task.Factory.StartNew(() => Laid(id, text, pictures, area), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            if (!laying.Wait(Budget)) return new Held(id, "timeout", clock.ElapsedMilliseconds);
        }
        catch (AggregateException ex) when (ex.InnerException is { } inner and not OutOfMemoryException)
        {
            escaped.Enqueue($"{id}: {inner.GetType().Name}: {inner.Message}");
            return new Held(id, "escaped", clock.ElapsedMilliseconds, Notes: $"{inner.GetType().Name}: {inner.Message} {inner.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}");
        }

        var ours = laying.Result;
        var ms = clock.ElapsedMilliseconds;

        using (theirs)
        using (ours.Page)
        {
            var said = File.Exists(pdf) ? Theirs(pdf) : null;

            // Asked for, both readings of the first page written down beside its tree: where the words part, and which of them differ.
            if (said is not null && Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS_TREES") == "1")
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(pages)!, "trees")).FullName, id + ".words.txt"),
                                  "theirs: " + string.Join(' ', said) + "\n\nours: " + string.Join(' ', ours.First) + "\n");

            double? recall = null, precision = null, anywhere = null;
            if (said is { Count: > 0 })
            {
                var common = Common(said, ours.First);
                recall = (double)common / said.Count;
                precision = ours.First.Count == 0 ? 0 : (double)common / ours.First.Count;
                anywhere = (double)Common(said, ours.All) / said.Count;
            }

            double? similarity = null, dx = null, dy = null;
            if (theirs is not null && ours.Page is not null)
            {
                var a = Inked(ours.Page);
                var b = Inked(theirs);
                similarity = Similarity(a, b);
                if (a.Box is { } mine && b.Box is { } yours)
                {
                    dx = (mine.Left - yours.Left) * Cell / Dpi * 25.4;
                    dy = (mine.Top - yours.Top) * Cell / Dpi * 25.4;
                }

                Beside(ours.Page, theirs, Path.Combine(pages, id + ".png"));
            }

            var status = theirs is null ? "no reference" : ours.Page is null ? "drew nothing" : "ok";
            return new Held(id, status, ms, ours.Sheets, said?.Count ?? 0, ours.First.Count, recall, precision, anywhere, similarity, dx, dy);
        }
    }

    /// <summary>The document laid for paper as the reader prints it, onto sheets <paramref name="area"/> large, and its first sheet drawn.</summary>
    private static Ours Laid(string id, string text, PackagePictures pictures, LayoutSize area)
    {
        var medium = AvaloniaMedium.OnThisThread;
        var print = new ContentPrint(id, ContentDocument.Of(text), AvaloniaStyles.Light, new ContentInputs(Pictures: SurfacePictures.Finding(pictures)), OdtParser.Language);

        using var sheets = print.Lay(area, medium);

        if (sheets.Count == 0) return new Ours(0, [], [], null);

        // A sheet of content with pages of its own holds the whole of what was laid, shown through its page: so the words of the document are
        // every word it holds, and the words of the first page those standing on it.
        var sheet = sheets.SheetAsync(0, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var words = sheet.SelfAndDescendants().Where(static piece => piece.Words is not null).ToList();
        var first = (sheets as ContentSheets)?.Pages[0].Page is { } shown
            ? words.Where(piece => piece.Bounds.Right > shown.Left && piece.Bounds.Left < shown.Right && piece.Bounds.Bottom > shown.Top && piece.Bounds.Top < shown.Bottom)
            : words;

    // Asked for, the first sheet's tree written down beside its picture: what drew each thing on it.
            if (Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS_TREES") == "1" && Environment.GetEnvironmentVariable("NEXAFLOW_ODT_CORPUS") is { } corpus)
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(corpus, "odt-fidelity", "trees")).FullName, id + ".txt"), PdfLayoutSnapshot.Of(sheet));

            using var painted = AvaloniaPainter.Painted(sheet, new LayoutRect(0, 0, area.Width, area.Height), Dpi / 96, Brushes.Black, Brushes.White);

            return new Ours(sheets.Count, Said(first), Said(words), painted is null ? null : SkiaPictures.Of(painted));
    }

    /// <summary>
    /// The words <paramref name="pieces"/> draw, in the order they were laid. A piece starting where the one before it ends, on the same line,
    /// carries on its word: a word set in runs of different looks — a letter coloured, a span for an edit's mark — is one word, as a reader
    /// and LibreOffice's PDF see it, not one for each run.
    /// </summary>
    private static List<string> Said(IEnumerable<LayoutPiece> pieces)
    {
        var text = new StringBuilder();
        LayoutRect? before = null;

        foreach (var piece in pieces)
        {
            var bounds = piece.Bounds;
            var gap = before is { } last ? bounds.Left - last.Right : double.NaN;
            var carriesOn = before is { } previous && gap > -Touching && gap < Touching && bounds.Top < previous.Bottom && bounds.Bottom > previous.Top;

            if (before is not null && !carriesOn) text.Append(' ');
            text.Append(piece.Words!.Glyphs.Text);
            before = bounds;
        }

        return Words(text.ToString());
    }

    /// <summary>
    /// The words LibreOffice's PDF of the first page draws, read from where its letters stand by the rule <see cref="Said"/> reads ours: a letter
    /// starting where the one before it ends, on the same line, carries on its word, whatever its size or face — so a capital set larger than
    /// the small capitals after it, or a letter in a span or a link of its own, is one word on both sides. The letters are taken line by line
    /// and left to right, not in the order the PDF draws them, which puts a link's letters after the rest of its line.
    /// </summary>
    private static List<string> Theirs(string pdf)
    {
        using var document = PdfDocument.Open(pdf, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        var text = new StringBuilder();

        foreach (var page in document.GetPages())
        {
            foreach (var line in Lines(page.Letters))
            {
                Letter? before = null;

                foreach (var letter in line)
                {
                    if (before is { } last)
                    {
    // Measured by the smaller: a space after a word stands apart from a capital set larger after it.
                        var size = Math.Max(1, Math.Min(letter.PointSize, last.PointSize));
                        var gap = letter.StartBaseLine.X - last.EndBaseLine.X;
                        if (gap > size * LetterGap || gap < -size * LetterGap) text.Append(' ');
                    }

                    text.Append(letter.Value);
                    before = letter;
                }

                text.Append(' ');
            }
        }

        return Words(text.ToString());
    }

    /// <summary>
    /// <paramref name="letters"/> in lines, top to bottom, each left to right: a letter whose baseline stands within half its size of the line's
    /// first joins that line — a raised or lowered letter its line's too. Spaces are left out, words told apart by the gaps between letters
    /// alone: LibreOffice draws spaces over a word it underlines or overlines, where they part nothing.
    /// </summary>
    private static List<List<Letter>> Lines(IReadOnlyList<Letter> letters)
    {
        letters = [.. letters.Where(static letter => !string.IsNullOrWhiteSpace(letter.Value))];
        var lines = new List<List<Letter>>();
        List<Letter>? line = null;

        foreach (var letter in letters.Where(static letter => letter.TextOrientation == TextOrientation.Horizontal).OrderByDescending(static letter => letter.StartBaseLine.Y))
        {
            if (line is null || line[0].StartBaseLine.Y - letter.StartBaseLine.Y > Math.Max(1, Math.Max(line[0].PointSize, letter.PointSize)) * 0.5)
                lines.Add(line = []);

            line.Add(letter);
        }

    for (var at = 0; at < lines.Count; at++)
        {
            lines[at].Sort(static (a, b) => a.StartBaseLine.X.CompareTo(b.StartBaseLine.X));
            lines[at] = Once(lines[at]);
        }

        // Letters turned on their side stand in no line: each run of them is read as the PDF draws it.
        var turned = letters.Where(static letter => letter.TextOrientation != TextOrientation.Horizontal).ToList();
        if (turned.Count > 0) lines.Add(turned);

        return lines;
    }

    /// <summary>
    /// <paramref name="line"/>, left to right, with each letter drawn twice kept once: a relief, a shadow or an outline is the same letter drawn
    /// again a little aside, which would otherwise read as letters of their own between the word's.
    /// </summary>
    private static List<Letter> Once(List<Letter> line)
    {
        var kept = new List<Letter>(line.Count);

        foreach (var letter in line)
        {
            var near = Math.Max(1, letter.PointSize) * LetterGap;
            var again = false;

            for (var back = kept.Count - 1; back >= 0 && kept[back].StartBaseLine.X > letter.StartBaseLine.X - near; back--)
                again |= kept[back].Value == letter.Value;

            if (!again) kept.Add(letter);
        }

        return kept;
    }

    /// <summary>A note that LibreOffice did or did not draw a document we could not read.</summary>
    private static string Referenced(string picture) => File.Exists(picture) ? "LibreOffice drew it; " : "LibreOffice did not draw it either; ";

    // ── Words ───────────────────────────────────────────────────────────────

    private static List<string> Words(string? text) =>
        text is null ? [] : [.. Word.Matches(text).Select(static match => match.Value.ToLowerInvariant())];

    /// <summary>How many of <paramref name="theirs"/> are among <paramref name="ours"/>, each word counted as often as both have it.</summary>
    private static int Common(List<string> theirs, List<string> ours)
    {
        var have = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var word in ours) have[word] = have.GetValueOrDefault(word) + 1;

        var common = 0;
        foreach (var word in theirs)
            if (have.TryGetValue(word, out var left) && left > 0)
            {
                have[word] = left - 1;
                common++;
            }

        return common;
    }

    // ── Look ────────────────────────────────────────────────────────────────

    /// <summary>A page cut into cells, each the share of it that is ink, and the cells its ink spans.</summary>
    private sealed record Cells(int Width, int Height, double[] Ink, (int Left, int Top)? Box);

    private static Cells Inked(SKBitmap page)
    {
        var width = Math.Max(1, page.Width / Cell);
        var height = Math.Max(1, page.Height / Cell);
        var ink = new double[width * height];
        var pixels = SkiaPictures.Bgra(page, page.Width, page.Height);

        for (var y = 0; y < height * Cell && y < page.Height; y++)
            for (var x = 0; x < width * Cell && x < page.Width; x++)
            {
                var at = ((y * page.Width) + x) * 4;
                var alpha = pixels[at + 3] / 255.0;
                var light = ((pixels[at] * 0.114) + (pixels[at + 1] * 0.587) + (pixels[at + 2] * 0.299)) / 255.0;
                ink[((y / Cell) * width) + (x / Cell)] += alpha * (1 - light) + 0;
            }

        int? left = null, top = null;
        for (var cell = 0; cell < ink.Length; cell++)
        {
            var (x, y) = (cell % width, cell / width);

            // The sheet's own edge is not the page's ink: our paper is drawn with its outline, theirs bare.
            ink[cell] = x < Edge || y < Edge || x >= width - Edge || y >= height - Edge ? 0 : ink[cell] / (Cell * Cell);
            if (ink[cell] < 0.02) continue;
            left = Math.Min(left ?? x, x);
            top ??= y;
        }

        return new Cells(width, height, Softened(ink, width, height), left is { } l && top is { } t ? (l, t) : null);
    }

    /// <summary>Each cell the mean of it and the cells round it, so ink a cell out of place still meets its fellow.</summary>
    private static double[] Softened(double[] ink, int width, int height)
    {
        var soft = new double[ink.Length];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                double sum = 0;
                var count = 0;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        if (x + dx >= 0 && x + dx < width && y + dy >= 0 && y + dy < height)
                        {
                            sum += ink[((y + dy) * width) + x + dx];
                            count++;
                        }

                soft[(y * width) + x] = sum / count;
            }

        return soft;
    }

    /// <summary>The ink two pages hold in common over the ink either holds — one where they are the same page, nought where nothing meets.</summary>
    private static double Similarity(Cells a, Cells b)
    {
        double common = 0, either = 0;
        for (var y = 0; y < Math.Max(a.Height, b.Height); y++)
            for (var x = 0; x < Math.Max(a.Width, b.Width); x++)
            {
                var one = x < a.Width && y < a.Height ? a.Ink[(y * a.Width) + x] : 0;
                var two = x < b.Width && y < b.Height ? b.Ink[(y * b.Width) + x] : 0;
                common += Math.Min(one, two);
                either += Math.Max(one, two);
            }

        // Two pages blank but for a speck of antialiasing are alike: there is nothing on either to tell them apart by.
        return a.Ink.Sum() < Blank && b.Ink.Sum() < Blank ? 1 : either == 0 ? 1 : common / either;
    }

    /// <summary>Ours beside theirs, each at half size, written to <paramref name="path"/>.</summary>
    private static void Beside(SKBitmap ours, SKBitmap theirs, string path)
    {
        var width = Math.Max(ours.Width, theirs.Width) / 2;
        var height = Math.Max(ours.Height, theirs.Height) / 2;

        using var both = new SKBitmap((width * 2) + 8, height);
        using (var canvas = new SKCanvas(both))
        {
            canvas.Clear(new SKColor(0x80, 0x80, 0x80));
            using var paint = new SKPaint();
            using var image = SKImage.FromBitmap(ours);
            using var other = SKImage.FromBitmap(theirs);
            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            canvas.DrawImage(image, new SKRect(0, 0, ours.Width / 2f, ours.Height / 2f), sampling, paint);
            canvas.DrawImage(other, new SKRect(width + 8, 0, width + 8 + (theirs.Width / 2f), theirs.Height / 2f), sampling, paint);
        }

        File.WriteAllBytes(path, SkiaPictures.Png(both));
    }

    // ── Reports ─────────────────────────────────────────────────────────────

    private static string Summary(List<Held> all, TimeSpan took)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{all.Count} document(s) in {took:hh\\:mm\\:ss}\n\n");

        foreach (var group in all.GroupBy(static row => row.Status).OrderByDescending(static group => group.Count()))
            text.Append(CultureInfo.InvariantCulture, $"{group.Count(),6}  {group.Key}\n");

        var measured = all.Where(static row => row.Measured).ToList();
        text.Append(CultureInfo.InvariantCulture, $"\n{measured.Count} measured against LibreOffice\n");
        Distribution(text, "recall", measured.Select(static row => row.Recall));
        Distribution(text, "precision", measured.Select(static row => row.Precision));
        Distribution(text, "anywhere", measured.Select(static row => row.Anywhere));
        Distribution(text, "similarity", measured.Select(static row => row.Similarity));
        Distribution(text, "|dx| mm", measured.Select(static row => row.Dx is { } dx ? Math.Abs(dx) : (double?)null));
        Distribution(text, "|dy| mm", measured.Select(static row => row.Dy is { } dy ? Math.Abs(dy) : (double?)null));
        Distribution(text, "ms", all.Where(static row => row.Status == "ok").Select(static row => (double?)row.Ms));

        Worst(text, "words LibreOffice sets on page 1 that we draw nowhere", measured.Where(static row => row.Anywhere is not null && row.TheirWords >= 5).OrderBy(static row => row.Anywhere));
        Worst(text, "first pages least alike", measured.Where(static row => row.Similarity is not null).OrderBy(static row => row.Similarity));
        Worst(text, "first pages breaking furthest from LibreOffice's", measured.Where(static row => row.Recall is not null && row.Anywhere >= 0.9).OrderBy(static row => Math.Min(row.Recall!.Value, row.Precision!.Value)));
        Worst(text, "slowest", all.OrderByDescending(static row => row.Ms));
        Worst(text, "not laid", all.Where(static row => row.Status is "escaped" or "timeout" or "unreadable" or "not text" or "drew nothing"));

        return text.ToString();
    }

    private static void Distribution(StringBuilder text, string name, IEnumerable<double?> values)
    {
        var sorted = values.OfType<double>().Order().ToList();
        if (sorted.Count == 0) return;

        double At(double share) => sorted[Math.Min(sorted.Count - 1, (int)(share * sorted.Count))];
        text.Append(CultureInfo.InvariantCulture,
                    $"  {name,-12} mean {sorted.Average(),8:0.###}  p10 {At(0.1),8:0.###}  p25 {At(0.25),8:0.###}  median {At(0.5),8:0.###}  p75 {At(0.75),8:0.###}  p90 {At(0.9),8:0.###}\n");
    }

    private static void Worst(StringBuilder text, string title, IEnumerable<Held> rows)
    {
        text.Append("\n== ").Append(title).Append('\n');
        foreach (var row in rows.Take(30))
            text.Append(CultureInfo.InvariantCulture,
                        $"  {row.Id}  {row.Status}  {row.Ms}ms  sheets {row.Sheets}  words {row.TheirWords}/{row.OurWords}  recall {F(row.Recall)}  precision {F(row.Precision)}  anywhere {F(row.Anywhere)}  similarity {F(row.Similarity)}  dx {F(row.Dx)}  dy {F(row.Dy)}  {row.Notes}\n");
    }

    private static string Review(List<Held> all)
    {
        var html = new StringBuilder("<!doctype html><meta charset=utf-8><title>ODT against LibreOffice</title>"
                                     + "<style>body{font:13px sans-serif}img{max-width:100%;border:1px solid #888}h2{margin-top:2em}</style>");

        void Section(string title, IEnumerable<Held> rows)
        {
            html.Append("<h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1>");
            foreach (var row in rows.Take(Reviewed))
                html.Append("<h2>").Append(row.Id).Append("</h2><p>")
                    .Append(CultureInfo.InvariantCulture, $"recall {F(row.Recall)} · precision {F(row.Precision)} · anywhere {F(row.Anywhere)} · similarity {F(row.Similarity)} · dx {F(row.Dx)} · dy {F(row.Dy)} mm · {row.Ms} ms · {row.Sheets} sheet(s)")
                    .Append("</p><p>ours (left) · LibreOffice (right)</p><img loading=lazy src=\"pages/").Append(row.Id).Append(".png\">");
        }

        var measured = all.Where(static row => row.Measured).ToList();
        Section("Least alike", measured.Where(static row => row.Similarity is not null).OrderBy(static row => row.Similarity));
        Section("Words not drawn", measured.Where(static row => row.Anywhere is not null && row.TheirWords >= 5).OrderBy(static row => row.Anywhere));

        return html.ToString();
    }

    private static string F(double? value) => value is { } some ? some.ToString("0.###", CultureInfo.InvariantCulture) : "";

    private static string Clean(string text) => text.Replace(',', ';').Replace('\n', ' ').Replace('\r', ' ');

    // ── A package's pictures ────────────────────────────────────────────────

    /// <summary>The pictures a package holds, by the path inside it a document names each by.</summary>
    private sealed class PackagePictures : IContentPictures
    {
        private readonly Dictionary<string, byte[]> _parts;

        private PackagePictures(Dictionary<string, byte[]> parts) => _parts = parts;

        public event EventHandler? Arrived { add { } remove { } }

        public static PackagePictures Of(byte[] package)
        {
            using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || entry.FullName.EndsWith('/') || entry.Length > 64L << 20) continue;

                using var read = entry.Open();
                using var bytes = new MemoryStream();
                read.CopyTo(bytes);
                parts[entry.FullName] = bytes.ToArray();
            }

            return new PackagePictures(parts);
        }

        public byte[]? Named(string named) => _parts.GetValueOrDefault(named.StartsWith("./", StringComparison.Ordinal) ? named[2..] : named);
    }
}
