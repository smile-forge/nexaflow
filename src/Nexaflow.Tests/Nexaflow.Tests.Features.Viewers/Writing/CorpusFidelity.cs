using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using SkiaSharp;
using System.Text.Json;
using Nexaflow.Markdown.Layout.Printing;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>
/// What a document of a corpus is read into before it is laid: its text in the language it is shown in, where its pictures are found, and what
/// to do once it has been laid — a package unpacked to be read, let go of.
/// </summary>
internal sealed record CorpusReading(string Text, IContentPictures? Pictures, Action? Done = null)
{
    /// <summary>How to tell what the document holds that the measures are read against — the features it uses, by a name the bar can
    /// name. Asked once the document's time is taken: telling it is the sweep's work, not reading's.</summary>
    public Func<IReadOnlyList<string>>? Tagging { get; init; }

    private IReadOnlyList<string>? _tags;

    /// <summary>What <see cref="Tagging"/> tells, asked the first time.</summary>
    public IReadOnlyList<string> Tags => _tags ??= Tagging?.Invoke() ?? [];
}

/// <summary>
/// A corpus of documents in one format read, each laid into its pages as the Writing page lays it, and its first page held against the same page
/// as another program drew it — the format-neutral half of a fidelity sweep, which a sweep for one format hands how to read a document of it.
/// <para>
/// A first page is held to the picture the reference drew of it, by how it looks: both pictures cut into cells <see cref="CellInches"/> square, each the
/// ink it holds, softened a cell either way, and the share of ink they hold in common (<c>similarity</c>, 1 where they are alike), with how far
/// apart the inked area of each page starts (<c>dx</c>, <c>dy</c>, millimetres) — margins and indents a pixel comparison would bury in its letters.
/// </para>
/// <para>
/// The corpus holds <c>documents\&lt;format&gt;\</c> beside the reference's renders in <c>renders\&lt;reference&gt;\&lt;format&gt;\</c>, as
/// <c>&lt;id&gt;.p1.png</c>, and what each was drawn at in <c>renders\&lt;reference&gt;\results.jsonl</c>: its resolution, and how its letters were
/// smoothed on the screen it was drawn on. Ours is painted at that resolution, its letters set as that screen set them
/// (<see cref="AvaloniaPainter.ScreenLetters"/>), so like is held to like. Everything a sweep writes goes beside the corpus in
/// <c>&lt;format&gt;-fidelity\</c>: <c>documents.csv</c>, every
/// document's measures; <c>pages\</c>, every first page, ours beside theirs; <c>summary.txt</c>, their distribution and the documents furthest
/// off; and <c>index.html</c>, the first pages least alike, to look at.
/// </para>
/// </summary>
/// <param name="format">The format's folder name and extension — <c>docx</c>.</param>
/// <param name="reference">The program the corpus was drawn by: its renders' folder, and its name in what is written.</param>
/// <param name="language">The language the read text is shown in.</param>
/// <param name="read">A document's file read, given a folder of its own to work in — or null for one that holds nothing to lay.</param>
internal sealed class CorpusFidelity(string format, (string Folder, string Name) reference, string language, Func<string, string, CorpusReading?> read,
                                     bool shown = false)
{
    /// <summary>The side of the square the look of a page is measured in: about a third of a line of body text, 1.3 mm.</summary>
    private const double CellInches = 1 / 19.2;

    /// <summary>The resolution a page is painted at where the reference drew nothing to take one from: a screen's at 100 %.</summary>
    private const double ScreenDpi = 96;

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

    private const string Header = "id,status,ms,sheets,similarity,dx_mm,dy_mm,notes,tags";

    /// <summary>
    /// Every document of <paramref name="corpus"/> in the format held against the reference — those <paramref name="only"/> names, by id, where it
    /// names any, and the first <paramref name="limit"/> where it is above nought — with what was written. Says what threw while it was read or laid.
    /// </summary>
    public IReadOnlyList<string> Sweep(string corpus, CorpusBar? bar, IReadOnlySet<string>? only = null, int limit = 0, int workers = 0)
    {
        var documents = Path.Combine(corpus, "documents", format);
        var drawn = FirstPages(corpus, Path.Combine(corpus, "renders", reference.Folder, "results.jsonl"));
        var work = Directory.CreateDirectory(Path.Combine(corpus, format + "-fidelity")).FullName;
        var pages = Directory.CreateDirectory(Path.Combine(work, "pages")).FullName;
        var unpacking = Nexaflow.Tests.Fixtures.TestTemp.CreateSubdirectory(format + "-fidelity-").FullName;

        var files = Directory.EnumerateFiles(documents, "*." + format).Order(StringComparer.Ordinal).ToList();
        if (only is { Count: > 0 }) files = [.. files.Where(file => only.Contains(Path.GetFileNameWithoutExtension(file)))];
        if (limit > 0) files = [.. files.Take(limit)];

        var held = new ConcurrentBag<Held>();
        var escaped = new ConcurrentQueue<string>();
        using var laying = new ThreadLocal<LayingThread>(static () => new LayingThread(), trackAllValues: true);
        var clock = Stopwatch.StartNew();

        // The largest first, so the run does not end on one long document while every other core is idle.
        Parallel.ForEach(Partitioner.Create(files.OrderByDescending(static file => new FileInfo(file).Length), EnumerablePartitionerOptions.NoBuffering),
                         new ParallelOptions { MaxDegreeOfParallelism = workers > 0 ? workers : Math.Max(1, Environment.ProcessorCount - 2) },
                         file => held.Add(this.Document(file, drawn, pages, Path.Combine(unpacking, Path.GetFileNameWithoutExtension(file)), escaped, laying)));

        // A document that ran out of time while every core was busy is laid again on its own, so only one too slow by itself is timed out.
        var all = held.ToList();
        for (var at = 0; at < all.Count; at++)
        {
            if (all[at].Status == "timeout" && files.FirstOrDefault(file => Path.GetFileNameWithoutExtension(file) == all[at].Id) is { } slow)
                all[at] = this.Document(slow, drawn, pages, Path.Combine(unpacking, all[at].Id), escaped, laying);
        }

        foreach (var thread in laying.Values) thread.Finish();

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

        foreach (var gate in new[] { CorpusBar.Laid, CorpusBar.Similarity })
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

        if (bar.LeastAlike is { } least && row.Similarity is { } alike && alike < least) yield return CorpusBar.Similarity;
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
            "similarity-median" => At(measured.Select(static row => row.Similarity), 0.5),
            "similarity-p25" => At(measured.Select(static row => row.Similarity), 0.25),
            "alike-share" => measured.Count > 0 ? (double)measured.Count(row => row.Similarity >= (bar.LeastAlike ?? 1)) / measured.Count : null,
            "render-median-ms" => At(all.Where(static row => row.Took is not null).Select(static row => (double?)row.Ms), 0.5),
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
    private sealed record Held(string Id, string Status, long Ms, int Sheets = 0, double? Similarity = null, double? Dx = null, double? Dy = null,
                               string Notes = "")
    {
        /// <summary>What the document holds, as its reading tagged it.</summary>
        public IReadOnlyList<string> Tags { get; init; } = [];

        /// <summary>How long each step to the first page painted took, where the document was laid.</summary>
        public StepTimes? Took { get; init; }

        public bool Measured => this.Similarity is not null;

        public string Csv() => string.Join(',', this.Id, this.Status, this.Ms, this.Sheets, F(this.Similarity), F(this.Dx), F(this.Dy), Clean(this.Notes),
                                           string.Join(' ', this.Tags));
    }

    /// <summary>What the sweep laid of a document: how many sheets, its first page, and how long each step to that page painted
    /// took — the test's own copy of the page for comparing it left out.</summary>
    private sealed record Ours(int Sheets, SKBitmap? Page, StepTimes Took);

    /// <summary>How long a document took from its file to its first page painted, step by step, in milliseconds: read into text,
    /// that text parsed, laid into sheets, the first sheet made, and painted.</summary>
    private readonly record struct StepTimes(double Read, double Parse, double Lay, double Sheet, double Paint)
    {
        public double Total => this.Read + this.Parse + this.Lay + this.Sheet + this.Paint;
    }

    /// <summary>A thread documents are laid on one after another, as the Writing page lays them on its one UI thread: the medium
    /// laying makes on it (<see cref="AvaloniaMedium.OnThisThread"/>), and the faces and outlines that medium holds, stay warm from
    /// one document to the next, so a document's time is its own and not a medium's first use. A document that outruns its
    /// budget keeps the thread, which is then given up.</summary>
    private sealed class LayingThread
    {
        private readonly BlockingCollection<Action> _work = [];

        public LayingThread() => new Thread(() =>
        {
            foreach (var work in _work.GetConsumingEnumerable()) work();
        }) { IsBackground = true, Name = "corpus laying" }.Start();

        /// <summary>What <paramref name="work"/> gives, done on this thread — or false where it outran <paramref name="budget"/>.
        /// What it throws is thrown here, wrapped as a task's.</summary>
        public bool TryRun<T>(Func<T> work, TimeSpan budget, out T result)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Add(() =>
            {
                try
                {
                    done.SetResult(work());
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            });

            if (!done.Task.Wait(budget))
            {
                result = default!;
                return false;
            }

            result = done.Task.Result;
            return true;
        }

        /// <summary>Lets the thread end once the work it holds is done.</summary>
        public void Finish() => _work.CompleteAdding();
    }

    /// <summary>Held by the document being read, laid and painted, so no two are timed at once.</summary>
    private readonly Lock alone = new();

    private Held Document(string file, IReadOnlyDictionary<string, Drawn> drawn, string pages, string folder, ConcurrentQueue<string> escaped,
                          ThreadLocal<LayingThread> laying)
    {
        var id = Path.GetFileNameWithoutExtension(file);
        var page = drawn.GetValueOrDefault(id);
        var referenced = page is not null && File.Exists(page.Picture);
        var dpi = referenced ? page!.Dpi : ScreenDpi;
        var area = referenced ? page!.Size : A4;

        // A document's time is its own: it is read, laid and painted while no other is, since documents laid side by side slow each
        // other many times over (memory, collection) and the time would say how many cores the sweep had. The rest runs side by side.
        CorpusReading? reading;
        TimeSpan opened;
        Ours ours;
        lock (alone)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                reading = read(file, folder);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                return new Held(id, "unreadable", clock.ElapsedMilliseconds, Notes: this.Referenced(page) + ex.Message);
            }

            if (reading is null) return new Held(id, "not text", clock.ElapsedMilliseconds, Notes: this.Referenced(page));
            opened = clock.Elapsed;

            try
            {
                if (!laying.Value!.TryRun(() => this.Laid(id, reading, area, dpi, page?.Letters), Budget, out ours))
                {
                    // Left to the document that outran it, which may never give it back.
                    laying.Value = new LayingThread();
                    reading.Done?.Invoke();
                    return new Held(id, "timeout", clock.ElapsedMilliseconds) { Tags = reading.Tags };
                }
            }
            catch (AggregateException ex) when (ex.InnerException is { } inner and not OutOfMemoryException)
            {
                reading.Done?.Invoke();
                escaped.Enqueue($"{id}: {inner.GetType().Name}: {inner.Message}");
                return new Held(id, "escaped", clock.ElapsedMilliseconds,
                                Notes: $"{inner.GetType().Name}: {inner.Message} {inner.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}") { Tags = reading.Tags };
            }
        }

        try
        {
            // From the file to its first page painted: read here, laid and painted on the laying thread.
            var took = ours.Took with { Read = opened.TotalMilliseconds };
            var ms = (long)Math.Round(took.Total);

            using var theirs = referenced ? SkiaPictures.Decoded(File.ReadAllBytes(page!.Picture)) : null;
            using (ours.Page)
            {
                double? similarity = null, dx = null, dy = null;
                if (theirs is not null && ours.Page is not null)
                {
                    var side = Math.Max(1, (int)Math.Round(dpi * CellInches));
                    var a = Inked(ours.Page, side);
                    var b = Inked(theirs, side);
                    similarity = Similarity(a, b);
                    if (a.Box is { } mine && b.Box is { } yours)
                    {
                        dx = (mine.Left - yours.Left) * side / dpi * 25.4;
                        dy = (mine.Top - yours.Top) * side / dpi * 25.4;
                    }

                    Beside(ours.Page, theirs, Path.Combine(pages, id + ".png"));
                }

                var status = theirs is null ? "no reference" : ours.Page is null ? "drew nothing" : "ok";
                return new Held(id, status, ms, ours.Sheets, similarity, dx, dy) { Tags = reading.Tags, Took = took };
            }
        }
        finally
        {
            reading.Done?.Invoke();
        }
    }

    /// <summary>The document laid for paper as the reader prints it, onto sheets <paramref name="area"/> large, and its first sheet drawn.</summary>
    private Ours Laid(string id, CorpusReading reading, LayoutSize area, double dpi, TextOptions? letters)
    {
        var clock = Stopwatch.StartNew();
        var medium = AvaloniaMedium.OnThisThread;
        var document = ContentDocument.Of(reading.Text);
        var parse = clock.Elapsed.TotalMilliseconds;
        var inputs = new ContentInputs(Pictures: SurfacePictures.Finding(reading.Pictures));

        // A reference drawn on screen is held against the page as the Writing page shows it, written in; one printed, against it laid for paper.
        using var sheets = shown ? Shown(document, inputs, area, medium) : new ContentPrint(id, document, AvaloniaStyles.Light, inputs, language).Lay(area, medium);
        var lay = clock.Elapsed.TotalMilliseconds;

        if (sheets.Count == 0) return new Ours(0, null, new StepTimes(0, parse, lay - parse, 0, 0));

        var sheet = sheets.SheetAsync(0, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var made = clock.Elapsed.TotalMilliseconds;
        using var painted = AvaloniaPainter.Painted(sheet, new LayoutRect(0, 0, area.Width, area.Height), dpi / 96, Brushes.Black, Brushes.White, letters: letters);
        var done = clock.Elapsed.TotalMilliseconds;

        return new Ours(sheets.Count, painted is null ? null : SkiaPictures.Of(painted), new StepTimes(0, parse, lay - parse, made - lay, done - made));
    }

    /// <summary>
    /// <paramref name="document"/> laid as a page showing it lays it — written in, in the way its language is first written in — and cut into
    /// sheets as paper would be, so its first page is the one a reader sees first.
    /// </summary>
    private IPrintedSheets Shown(ContentDocument document, ContentInputs inputs, LayoutSize area, ILayoutMedium medium)
    {
        var room = ContentPrint.Room(area);
        var laid = new ContentEngine(medium, AvaloniaStyles.Light, inputs).Lay(language, document, AvaloniaStyles.Light, room.Width, readOnly: false);
        return new ContentSheets(laid, PaperPages.Cut(laid, room), area, AvaloniaStyles.Light, medium);
    }

    /// <summary>A note that the reference did or did not draw a document we could not read.</summary>
    private string Referenced(Drawn? page) => page is not null && File.Exists(page.Picture) ? $"{reference.Name} drew it; " : $"{reference.Name} did not draw it either; ";

    /// <summary>The first page the reference drew of a document: its picture, the page's size (in 1/96 inch, as ours is laid), the resolution it
    /// was drawn at, and how its letters were set — those of the screen it was drawn on, or null where it was drawn as a picture is
    /// (<see cref="AvaloniaPainter.Painted"/>'s own).</summary>
    private sealed record Drawn(string Picture, LayoutSize Size, double Dpi, TextOptions? Letters);

    /// <summary>
    /// The first page the reference drew of each document of <paramref name="corpus"/>, by id, as its renders' <paramref name="record"/> says — the
    /// latest attempt at each, a page drawn on a screen with the letters that screen set.
    /// </summary>
    private static Dictionary<string, Drawn> FirstPages(string corpus, string record)
    {
        var drawn = new Dictionary<string, Drawn>(StringComparer.Ordinal);
        if (!File.Exists(record)) return drawn;

        // Shared with whatever is still appending to it: the reference may be drawing the rest of the corpus.
        using var reader = new StreamReader(new FileStream(record, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var attempt = JsonDocument.Parse(line);
            var root = attempt.RootElement;
            var id = root.GetProperty("id").GetString()!;
            drawn.Remove(id);
            if (!root.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array) continue;

            foreach (var page in pages.EnumerateArray())
            {
                if (page.GetProperty("page").GetInt32() != 1 || !page.TryGetProperty("png", out var png) || png.ValueKind != JsonValueKind.String) continue;
                var dpi = page.TryGetProperty("dpi", out var at) && at.ValueKind == JsonValueKind.Number ? at.GetDouble() : root.GetProperty("dpi").GetDouble();
                var letters = page.TryGetProperty("letters", out var set) && set.ValueKind == JsonValueKind.String
                    ? set.GetString() switch
                    {
                        "subpixel" => AvaloniaPainter.ScreenLetters(TextRenderingMode.SubpixelAntialias),
                        "greyscale" => AvaloniaPainter.ScreenLetters(TextRenderingMode.Antialias),
                        "none" => AvaloniaPainter.ScreenLetters(TextRenderingMode.Alias),
                        var other => throw new InvalidDataException($"{record}: {id}'s first page has letters '{other}', which no screen sets"),
                    }
                    : (TextOptions?)null;
                var size = new LayoutSize(page.GetProperty("pageWidthPt").GetDouble() / 72 * 96, page.GetProperty("pageHeightPt").GetDouble() / 72 * 96);
                drawn[id] = new Drawn(Path.Combine(corpus, png.GetString()!), size, dpi, letters);
            }
        }

        return drawn;
    }

    // ── Words ───────────────────────────────────────────────────────────────

    // ── Look ────────────────────────────────────────────────────────────────

    /// <summary>A page cut into cells, each the share of it that is ink, and the cells its ink spans.</summary>
    private sealed record Cells(int Width, int Height, double[] Ink, (int Left, int Top)? Box);

    private static Cells Inked(SKBitmap page, int side)
    {
        var width = Math.Max(1, page.Width / side);
        var height = Math.Max(1, page.Height / side);
        var ink = new double[width * height];
        var pixels = SkiaPictures.Bgra(page, page.Width, page.Height);

        for (var y = 0; y < height * side && y < page.Height; y++)
            for (var x = 0; x < width * side && x < page.Width; x++)
            {
                var at = ((y * page.Width) + x) * 4;
                var alpha = pixels[at + 3] / 255.0;
                var light = ((pixels[at] * 0.114) + (pixels[at + 1] * 0.587) + (pixels[at + 2] * 0.299)) / 255.0;
                ink[((y / side) * width) + (x / side)] += alpha * (1 - light);
            }

        int? left = null, top = null;
        for (var cell = 0; cell < ink.Length; cell++)
        {
            var (x, y) = (cell % width, cell / width);

            // The sheet's own edge is not the page's ink: our paper is drawn with its outline, theirs with the edge their screen draws round it.
            ink[cell] = x < Edge || y < Edge || x >= width - Edge || y >= height - Edge ? 0 : ink[cell] / (side * side);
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
        // Pixel for pixel: the two were drawn at one resolution, and how each set its letters is what is looked at.
        var width = Math.Max(ours.Width, theirs.Width);
        var height = Math.Max(ours.Height, theirs.Height);

        using var both = new SKBitmap((width * 2) + 8, height);
        using (var canvas = new SKCanvas(both))
        {
            canvas.Clear(new SKColor(0x80, 0x80, 0x80));
            using var image = SKImage.FromBitmap(ours);
            using var other = SKImage.FromBitmap(theirs);
            var asIs = new SKSamplingOptions(SKFilterMode.Nearest);
            canvas.DrawImage(image, 0, 0, asIs);
            canvas.DrawImage(other, width + 8, 0, asIs);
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
        Distribution(text, "similarity", measured.Select(static row => row.Similarity));
        Distribution(text, "|dx| mm", measured.Select(static row => row.Dx is { } dx ? Math.Abs(dx) : (double?)null));
        Distribution(text, "|dy| mm", measured.Select(static row => row.Dy is { } dy ? Math.Abs(dy) : (double?)null));
        var laid = all.Where(static row => row.Took is not null).ToList();
        text.Append(CultureInfo.InvariantCulture, $"\n{laid.Count} laid, from the file to the first page painted, in ms\n");
        Distribution(text, "ms", laid.Select(static row => (double?)row.Ms));
        Distribution(text, "read", laid.Select(static row => row.Took?.Read));
        Distribution(text, "parse", laid.Select(static row => row.Took?.Parse));
        Distribution(text, "lay", laid.Select(static row => row.Took?.Lay));
        Distribution(text, "sheet 1", laid.Select(static row => row.Took?.Sheet));
        Distribution(text, "paint", laid.Select(static row => row.Took?.Paint));

        Worst(text, "first pages least alike", measured.OrderBy(static row => row.Similarity));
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
                        $"  {row.Id}  {row.Status}  {row.Ms}ms  sheets {row.Sheets}  similarity {F(row.Similarity)}  dx {F(row.Dx)}  dy {F(row.Dy)}  {row.Notes}\n");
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
                    .Append(CultureInfo.InvariantCulture, $"similarity {F(row.Similarity)} · dx {F(row.Dx)} · dy {F(row.Dy)} mm · {row.Ms} ms · {row.Sheets} sheet(s)")
                    .Append("</p><p>ours (left) · ").Append(WebUtility.HtmlEncode(reference.Name)).Append(" (right)</p><img loading=lazy src=\"pages/").Append(row.Id).Append(".png\">");
        }

        var measured = all.Where(static row => row.Measured).ToList();
        Section("Least alike", measured.OrderBy(static row => row.Similarity));

        return html.ToString();
    }

    private static string F(double? value) => value is { } some ? some.ToString("0.###", CultureInfo.InvariantCulture) : "";

    private static string Clean(string text) => text.Replace(',', ';').Replace('\n', ' ').Replace('\r', ' ');
}
