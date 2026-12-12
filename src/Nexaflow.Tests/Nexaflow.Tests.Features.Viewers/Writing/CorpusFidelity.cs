using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Features.Pdf;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using SkiaSharp;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>
/// What a document of a corpus is read into before it is laid: its text in the language it is shown in, where its pictures are found, and what
/// to do once it has been laid — a package unpacked to be read, let go of.
/// </summary>
internal sealed record CorpusReading(string Text, IContentPictures? Pictures, Action? Done = null)
{
    /// <summary>What the document holds that the measures are read against — the features it uses, by a name the bar can name.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>
/// A corpus of documents in one format read, each laid into its pages as the Writing page lays it, and its first page held against the same page
/// as another program drew it — the format-neutral half of a fidelity sweep, which a sweep for one format hands how to read a document of it.
/// <para>
/// Two renderers of a flowing format agree on what a page says long before they agree on its pixels — faces, hinting and a line broken a word
/// sooner all move ink — so a first page is held two ways. <em>Its words</em>: the words the reference set on its first page (read from the PDF
/// it wrote) against the words ours sets on its first — how many of theirs ours has there (<c>recall</c>), how many of ours they have
/// (<c>precision</c>) — and how many of theirs ours draws anywhere in the document (<c>anywhere</c>), which tells a page that breaks elsewhere
/// from content not drawn at all. <em>Its look</em>: both pictures cut into <see cref="Cell"/>-pixel cells, each the ink it holds, softened a
/// cell either way, and the share of ink they hold in common (<c>similarity</c>), with how far apart the inked area of each page starts
/// (<c>dx</c>, <c>dy</c>, millimetres) — margins and indents a pixel comparison would bury in its letters.
/// </para>
/// <para>
/// The corpus holds <c>documents\&lt;format&gt;\</c> beside the reference's renders in <c>renders\&lt;reference&gt;\&lt;format&gt;\</c>, as
/// <c>&lt;id&gt;.p1.png</c> and <c>&lt;id&gt;.p1.pdf</c>. Everything a sweep writes goes beside the corpus in
/// <c>&lt;format&gt;-fidelity\</c>: <c>documents.csv</c>, every document's measures and a sample of the words of theirs ours draws nowhere; <c>pages\</c>, every first page, ours beside theirs;
/// <c>summary.txt</c>, their distribution and the documents furthest off; and <c>index.html</c>, the worst first pages to look at.
/// </para>
/// </summary>
/// <param name="format">The format's folder name and extension — <c>docx</c>.</param>
/// <param name="reference">The program the corpus was drawn by: its renders' folder, and its name in what is written.</param>
/// <param name="language">The language the read text is shown in.</param>
/// <param name="read">A document's file read, given a folder of its own to work in — or null for one that holds nothing to lay.</param>
internal sealed class CorpusFidelity(string format, (string Folder, string Name) reference, string language, Func<string, string, CorpusReading?> read)
{
    /// <summary>The resolution the reference's pages were drawn at, and ours are.</summary>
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

    /// <summary>A sheet's size where the reference drew nothing to take one from: A4.</summary>
    private static readonly LayoutSize A4 = new(210 / 25.4 * 96, 297 / 25.4 * 96);

    /// <summary>
    /// A word: letters and digits run together — except in the scripts that write no space between words (Chinese, Japanese kana, Thai, Lao,
    /// Khmer, Myanmar), where each letter counts alone. There a run between punctuation is a whole sentence, which a line broken a character
    /// sooner, or a PDF reader's cut, makes a different "word" while every character is drawn; letter by letter, what is drawn is counted.
    /// </summary>
    private static readonly Regex Word = new(
        @"(?=[\p{L}\p{N}])[\p{IsCJKUnifiedIdeographs}\p{IsCJKUnifiedIdeographsExtensionA}\p{IsCJKCompatibilityIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsThai}\p{IsLao}\p{IsKhmer}\p{IsMyanmar}]"
        + @"|[\p{L}\p{N}-[\p{IsCJKUnifiedIdeographs}\p{IsCJKUnifiedIdeographsExtensionA}\p{IsCJKCompatibilityIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsThai}\p{IsLao}\p{IsKhmer}\p{IsMyanmar}]]+",
        RegexOptions.Compiled);

    private const string Header = "id,status,ms,sheets,their_words,our_words,recall,precision,anywhere,similarity,dx_mm,dy_mm,notes,tags,missing";

    /// <summary>
    /// Every document of <paramref name="corpus"/> in the format held against the reference — those <paramref name="only"/> names, by id, where it
    /// names any, and the first <paramref name="limit"/> where it is above nought — with what was written. Says what threw while it was read or laid.
    /// </summary>
    public IReadOnlyList<string> Sweep(string corpus, CorpusBar? bar, IReadOnlySet<string>? only = null, int limit = 0)
    {
        var documents = Path.Combine(corpus, "documents", format);
        var renders = Path.Combine(corpus, "renders", reference.Folder, format);
        var work = Directory.CreateDirectory(Path.Combine(corpus, format + "-fidelity")).FullName;
        var pages = Directory.CreateDirectory(Path.Combine(work, "pages")).FullName;
        var unpacking = Nexaflow.Tests.Fixtures.TestTemp.CreateSubdirectory(format + "-fidelity-").FullName;

        var files = Directory.EnumerateFiles(documents, "*." + format).Order(StringComparer.Ordinal).ToList();
        if (only is { Count: > 0 }) files = [.. files.Where(file => only.Contains(Path.GetFileNameWithoutExtension(file)))];
        if (limit > 0) files = [.. files.Take(limit)];

        var held = new ConcurrentBag<Held>();
        var escaped = new ConcurrentQueue<string>();
        var clock = Stopwatch.StartNew();

        // The largest first, so the run does not end on one long document while every other core is idle.
        Parallel.ForEach(Partitioner.Create(files.OrderByDescending(static file => new FileInfo(file).Length), EnumerablePartitionerOptions.NoBuffering),
                         new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) },
                         file => held.Add(this.Document(file, renders, pages, Path.Combine(unpacking, Path.GetFileNameWithoutExtension(file)), escaped)));

        // A document that ran out of time while every core was busy is laid again on its own, so only one too slow by itself is timed out.
        var all = held.ToList();
        for (var at = 0; at < all.Count; at++)
            if (all[at].Status == "timeout" && files.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == all[at].Id) is { } slow)
                all[at] = this.Document(slow, renders, pages, Path.Combine(unpacking, all[at].Id), escaped);

        all = [.. all.OrderBy(static row => row.Id, StringComparer.Ordinal)];
        File.WriteAllLines(Path.Combine(work, "documents.csv"), [Header, .. all.Select(static row => row.Csv())]);
        File.WriteAllText(Path.Combine(work, "summary.txt"), this.Summary(all, clock.Elapsed));
        File.WriteAllText(Path.Combine(work, "index.html"), this.Review(all));

        // The measures over the corpus are held only where all of it was swept; the gates every document passes, wherever it was.
        return bar is null ? [.. escaped] : [.. escaped, .. Barred(all, bar, whole: only is not { Count: > 0 } && limit <= 0, work)];
    }

    // ── The bar ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="all"/> held against <paramref name="bar"/>: every document against the gates it passes, by the ledger, and — where
    /// <paramref name="whole"/> says the corpus was swept whole — every measure against its baseline; what failed. How far each measure stands
    /// from its target goes in the summary, and the ledger as this sweep would write it beside it, <c>ledger-proposed.txt</c>.
    /// </summary>
    private static List<string> Barred(List<Held> all, CorpusBar bar, bool whole, string work)
    {
        var failures = new List<string>();
        var report = new StringBuilder("\n== the bar\n");

        var gated = all.SelectMany(row => Gates(row, bar).Select(gate => (Row: row, Gate: gate))).ToList();
        var failing = gated.Select(static pair => (pair.Row.Id, pair.Gate)).ToHashSet();
        var swept = all.Select(static row => row.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var (row, gate) in gated)
            if (!bar.Ledger.ContainsKey((row.Id, gate))) failures.Add($"{row.Id} fails the {gate} gate, and the ledger does not let it through");

        foreach (var (id, gate) in bar.Ledger.Keys)
            if (swept.Contains(id) && !failing.Contains((id, gate))) failures.Add($"{id} passes the {gate} gate now: take it out of the ledger");

        foreach (var gate in new[] { CorpusBar.Laid, CorpusBar.Words, CorpusBar.Similarity })
            report.Append(CultureInfo.InvariantCulture,
                          $"  gate {gate,-10} {gated.Count(pair => pair.Gate == gate),6} document(s) below it, {bar.Ledger.Keys.Count(key => key.Gate == gate),6} in the ledger\n");

        if (whole)
            foreach (var measure in bar.Measures)
            {
                if (Measured(measure.Name, all, bar) is not { } value) continue;

                var standing = measure.AsGood(value, measure.Target) ? "target met"
                    : measure.AsGood(value, measure.Baseline) ? $"{Math.Abs(measure.Target - value):0.###} short of the target" : "BELOW ITS BASELINE";
                report.Append(CultureInfo.InvariantCulture,
                              $"  {measure.Name,-18} {value,10:0.###}   target {measure.Target,8:0.###}   baseline {measure.Baseline,8:0.###}   {standing}\n");

                if (!measure.AsGood(value, measure.Baseline))
                    failures.Add($"{measure.Name} came to {value:0.###}, below its baseline {measure.Baseline:0.###}");
                else if (!measure.AsGood(measure.Baseline, value))
                    report.Append(CultureInfo.InvariantCulture, $"    the baseline can rise to {value:0.###}\n");
            }
        else
            report.Append("  measures are held only when the whole corpus is swept\n");

        File.AppendAllText(Path.Combine(work, "summary.txt"), report.ToString());
        File.WriteAllLines(Path.Combine(work, "ledger-proposed.txt"),
                           ["# <id> <gate> <why> — the documents this sweep found below a gate, with why where the ledger said it, else what they hold.",
                            .. gated.OrderBy(static pair => pair.Gate, StringComparer.Ordinal).ThenBy(static pair => pair.Row.Id, StringComparer.Ordinal)
                                    .Select(pair => $"{pair.Row.Id} {pair.Gate} {bar.Ledger.GetValueOrDefault((pair.Row.Id, pair.Gate)) ?? Why(pair.Row, pair.Gate)}")]);

        return failures;
    }

    /// <summary>The gates <paramref name="row"/> falls below.</summary>
    private static IEnumerable<string> Gates(Held row, CorpusBar bar)
    {
        if (row.Status is "escaped" or "timeout" or "unreadable" or "not text" or "drew nothing") yield return CorpusBar.Laid;

        if (bar.LeastWords is { } least && row.Anywhere is { } drawn && row.TheirWords >= 5 && drawn < least) yield return CorpusBar.Words;

        if (row.Similarity is { } alike && bar.Looks.Any(look => alike < look.Least && row.Tags.Any(tag => tag.StartsWith(look.Prefix, StringComparison.Ordinal))))
            yield return CorpusBar.Similarity;
    }

    /// <summary>Why a document falls below a gate, as far as a sweep can tell: what stopped it being laid, else what it holds.</summary>
    private static string Why(Held row, string gate) =>
        gate == CorpusBar.Laid ? Clean($"{row.Status}: {row.Notes}").Trim()
        : row.Tags.Count > 0 ? $"not yet looked at; holds {string.Join(", ", row.Tags)}" : "not yet looked at";

    /// <summary>What the measure <paramref name="name"/> comes to over <paramref name="all"/>, or null where nothing was measured for it.</summary>
    private static double? Measured(string name, List<Held> all, CorpusBar bar)
    {
        var measured = all.Where(static row => row.Measured).ToList();
        return name switch
        {
            "recall-median" => At(measured.Select(static row => row.Recall), 0.5),
            "recall-p25" => At(measured.Select(static row => row.Recall), 0.25),
            "precision-median" => At(measured.Select(static row => row.Precision), 0.5),
            "precision-p25" => At(measured.Select(static row => row.Precision), 0.25),
            "similarity-median" => At(measured.Select(static row => row.Similarity), 0.5),
            "similarity-p25" => At(measured.Select(static row => row.Similarity), 0.25),
            "words-drawn" => measured.Where(static row => row.Anywhere is not null && row.TheirWords >= 5).ToList() is { Count: > 0 } worded
                ? (double)worded.Count(row => row.Anywhere >= (bar.LeastWords ?? 1)) / worded.Count
                : null,
            "lay-p90-ms" => At(all.Where(static row => row.Status == "ok").Select(static row => (double?)row.Ms), 0.9),
            _ => throw new InvalidDataException($"the bar names a measure no sweep makes: {name}"),
        };
    }

    /// <summary>The value <paramref name="share"/> of the way along <paramref name="values"/> sorted, or null where there are none.</summary>
    private static double? At(IEnumerable<double?> values, double share)
    {
        var sorted = values.OfType<double>().Order().ToList();
        return sorted.Count == 0 ? null : sorted[Math.Min(sorted.Count - 1, (int)(share * sorted.Count))];
    }

    // ── One document ────────────────────────────────────────────────────────

    /// <summary>How one document fared.</summary>
    private sealed record Held(string Id, string Status, long Ms, int Sheets = 0, int TheirWords = 0, int OurWords = 0, double? Recall = null,
                               double? Precision = null, double? Anywhere = null, double? Similarity = null, double? Dx = null, double? Dy = null,
                               string Notes = "")
    {
        /// <summary>What the document holds, as its reading tagged it.</summary>
        public IReadOnlyList<string> Tags { get; init; } = [];

        /// <summary>Up to a dozen of the words the reference set on its first page that ours draws nowhere, in the order they come.</summary>
        public string Missing { get; init; } = "";

        public bool Measured => this.Recall is not null || this.Similarity is not null;

        public string Csv() => string.Join(',', this.Id, this.Status, this.Ms, this.Sheets, this.TheirWords, this.OurWords, F(this.Recall), F(this.Precision),
                                           F(this.Anywhere), F(this.Similarity), F(this.Dx), F(this.Dy), Clean(this.Notes), string.Join(' ', this.Tags), Clean(this.Missing));
    }

    /// <summary>What laying a document came to: its sheets, the words of its first and of all of them, and its first page drawn.</summary>
    private sealed record Ours(int Sheets, List<string> First, List<string> All, SKBitmap? Page);

    private Held Document(string file, string renders, string pages, string folder, ConcurrentQueue<string> escaped)
    {
        var id = Path.GetFileNameWithoutExtension(file);
        var picture = Path.Combine(renders, id + ".p1.png");
        var pdf = Path.Combine(renders, id + ".p1.pdf");
        var clock = Stopwatch.StartNew();

        CorpusReading? reading;
        try
        {
            reading = read(file, folder);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return new Held(id, "unreadable", clock.ElapsedMilliseconds, Notes: this.Referenced(picture) + ex.Message);
        }

        if (reading is null) return new Held(id, "not text", clock.ElapsedMilliseconds, Notes: this.Referenced(picture));

        try
        {
            SKBitmap? theirs = File.Exists(picture) ? SkiaPictures.Decoded(File.ReadAllBytes(picture)) : null;
            var area = theirs is null ? A4 : new LayoutSize(theirs.Width / Dpi * 96, theirs.Height / Dpi * 96);

            var laying = Task.Factory.StartNew(() => this.Laid(id, reading, area), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                if (!laying.Wait(Budget)) return new Held(id, "timeout", clock.ElapsedMilliseconds) { Tags = reading.Tags };
            }
            catch (AggregateException ex) when (ex.InnerException is { } inner and not OutOfMemoryException)
            {
                escaped.Enqueue($"{id}: {inner.GetType().Name}: {inner.Message}");
                return new Held(id, "escaped", clock.ElapsedMilliseconds,
                                Notes: $"{inner.GetType().Name}: {inner.Message} {inner.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}") { Tags = reading.Tags };
            }

            var ours = laying.Result;
            var ms = clock.ElapsedMilliseconds;

            using (theirs)
            using (ours.Page)
            {
                var said = File.Exists(pdf) ? Words(new PdfTextExtractor(new PdfConfig { IncludeMetadata = false }, VirtualFileSystem.Instance)
                                                        .ExtractAsync(pdf, 64L << 20, CancellationToken.None).GetAwaiter().GetResult()) : null;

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
                return new Held(id, status, ms, ours.Sheets, said?.Count ?? 0, ours.First.Count, recall, precision, anywhere, similarity, dx, dy)
                {
                    Tags = reading.Tags,
                    Missing = said is { Count: > 0 } ? Lacking(said, ours.All) : "",
                };
            }
        }
        finally
        {
            reading.Done?.Invoke();
        }
    }

    /// <summary>The document laid for paper as the reader prints it, onto sheets <paramref name="area"/> large, and its first sheet drawn.</summary>
    private Ours Laid(string id, CorpusReading reading, LayoutSize area)
    {
        var medium = AvaloniaMedium.OnThisThread;
        var print = new ContentPrint(id, ContentDocument.Of(reading.Text), AvaloniaStyles.Light,
                                     new ContentInputs(Pictures: SurfacePictures.Finding(reading.Pictures)), language);

        using var sheets = print.Lay(area, medium);

        if (sheets.Count == 0) return new Ours(0, [], [], null);

        // A sheet of content with pages of its own holds the whole of what was laid, shown through its page: so the words of the document are
        // every word it draws — its text, and the labels, numbers and captions drawn beside it — and the words of the first page those drawn on it.
        var sheet = sheets.SheetAsync(0, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var words = sheet.SelfAndDescendants().Select(static piece => (piece.Bounds, Text: Drawn(piece))).Where(static drawn => drawn.Text.Length > 0).ToList();
        var first = (sheets as ContentSheets)?.Pages[0].Page is { } shown
            ? words.Where(drawn => drawn.Bounds.Right > shown.Left && drawn.Bounds.Left < shown.Right && drawn.Bounds.Bottom > shown.Top && drawn.Bounds.Top < shown.Bottom)
            : words;

        using var painted = AvaloniaPainter.Painted(sheet, new LayoutRect(0, 0, area.Width, area.Height), Dpi / 96, Brushes.Black, Brushes.White);

        return new Ours(sheets.Count, Words(string.Join(' ', first.Select(static drawn => drawn.Text))),
                        Words(string.Join(' ', words.Select(static drawn => drawn.Text))), painted is null ? null : SkiaPictures.Of(painted));
    }

    /// <summary>The text <paramref name="piece"/> draws itself, its text marks' one after another; empty when it draws none.</summary>
    private static string Drawn(LayoutPiece piece)
    {
        var text = new StringBuilder();
        foreach (var mark in piece.Marks)
            if (mark is TextMark { Glyphs.Text: { Length: > 0 } said })
                text.Append(said).Append(' ');
        return text.ToString();
    }

    /// <summary>A note that the reference did or did not draw a document we could not read.</summary>
    private string Referenced(string picture) => File.Exists(picture) ? $"{reference.Name} drew it; " : $"{reference.Name} did not draw it either; ";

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

    /// <summary>Up to a dozen of <paramref name="theirs"/> that <paramref name="ours"/> lacks, each named once, in the order they come.</summary>
    private static string Lacking(List<string> theirs, List<string> ours)
    {
        var have = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var word in ours) have[word] = have.GetValueOrDefault(word) + 1;

        var lacking = new List<string>();
        foreach (var word in theirs)
        {
            if (have.TryGetValue(word, out var left) && left > 0)
            {
                have[word] = left - 1;
                continue;
            }

            if (!lacking.Contains(word)) lacking.Add(word);
            if (lacking.Count == 12) break;
        }

        return string.Join(' ', lacking);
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
                ink[((y / Cell) * width) + (x / Cell)] += alpha * (1 - light);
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

    private string Summary(List<Held> all, TimeSpan took)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{all.Count} document(s) in {took:hh\\:mm\\:ss}\n\n");

        foreach (var group in all.GroupBy(static row => row.Status).OrderByDescending(static group => group.Count()))
            text.Append(CultureInfo.InvariantCulture, $"{group.Count(),6}  {group.Key}\n");

        var measured = all.Where(static row => row.Measured).ToList();
        text.Append(CultureInfo.InvariantCulture, $"\n{measured.Count} measured against {reference.Name}\n");
        Distribution(text, "recall", measured.Select(static row => row.Recall));
        Distribution(text, "precision", measured.Select(static row => row.Precision));
        Distribution(text, "anywhere", measured.Select(static row => row.Anywhere));
        Distribution(text, "similarity", measured.Select(static row => row.Similarity));
        Distribution(text, "|dx| mm", measured.Select(static row => row.Dx is { } dx ? Math.Abs(dx) : (double?)null));
        Distribution(text, "|dy| mm", measured.Select(static row => row.Dy is { } dy ? Math.Abs(dy) : (double?)null));
        Distribution(text, "ms", all.Where(static row => row.Status == "ok").Select(static row => (double?)row.Ms));

        Worst(text, $"words {reference.Name} sets on page 1 that we draw nowhere",
              measured.Where(static row => row.Anywhere is not null && row.TheirWords >= 5).OrderBy(static row => row.Anywhere));
        Worst(text, "first pages least alike", measured.Where(static row => row.Similarity is not null).OrderBy(static row => row.Similarity));
        Worst(text, $"first pages breaking furthest from {reference.Name}'s",
              measured.Where(static row => row.Recall is not null && row.Anywhere >= 0.9).OrderBy(static row => Math.Min(row.Recall!.Value, row.Precision!.Value)));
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

    private string Review(List<Held> all)
    {
        var html = new StringBuilder($"<!doctype html><meta charset=utf-8><title>{WebUtility.HtmlEncode(format)} against {WebUtility.HtmlEncode(reference.Name)}</title>"
                                     + "<style>body{font:13px sans-serif}img{max-width:100%;border:1px solid #888}h2{margin-top:2em}</style>");

        void Section(string title, IEnumerable<Held> rows)
        {
            html.Append("<h1>").Append(WebUtility.HtmlEncode(title)).Append("</h1>");
            foreach (var row in rows.Take(Reviewed))
                html.Append("<h2>").Append(row.Id).Append("</h2><p>")
                    .Append(CultureInfo.InvariantCulture, $"recall {F(row.Recall)} · precision {F(row.Precision)} · anywhere {F(row.Anywhere)} · similarity {F(row.Similarity)} · dx {F(row.Dx)} · dy {F(row.Dy)} mm · {row.Ms} ms · {row.Sheets} sheet(s)")
                    .Append("</p><p>ours (left) · ").Append(WebUtility.HtmlEncode(reference.Name)).Append(" (right)</p><img loading=lazy src=\"pages/").Append(row.Id).Append(".png\">");
        }

        var measured = all.Where(static row => row.Measured).ToList();
        Section("Least alike", measured.Where(static row => row.Similarity is not null).OrderBy(static row => row.Similarity));
        Section("Words not drawn", measured.Where(static row => row.Anywhere is not null && row.TheirWords >= 5).OrderBy(static row => row.Anywhere));

        return html.ToString();
    }

    private static string F(double? value) => value is { } some ? some.ToString("0.###", CultureInfo.InvariantCulture) : "";

    private static string Clean(string text) => text.Replace(',', ';').Replace('\n', ' ').Replace('\r', ' ');
}
