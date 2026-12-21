using System.Diagnostics;
using System.IO;
using System.Text.Json;

using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Tests.Features.Pdf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Printing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Avalonia.Threading;

namespace Nexaflow.Tests.Features.Printing;

/// <summary>
/// What printing a document costs, as the printer pays for it — run by hand, to see whether a change to how content is printed moved it.
///
/// <para>
/// Opt-in: set <c>NEXAFLOW_PRINT_BENCH</c> to a folder and each run writes one <c>print-bench-*.json</c> there; set
/// <c>NEXAFLOW_PRINT_PDF</c> to a long PDF to print that too. A long markdown document is always printed: the repository's own
/// <c>docs/MarkdownSupport.md</c>. A timing is a comparison, not an absolute: runs are only compared on one machine, in one
/// configuration.
/// </para>
/// <para>
/// Each document is printed as the printer prints it — laid for a letter sheet, then every sheet painted in turn — and timed to the
/// sheets being laid, to the first sheet painted and to the last; and what is held while it prints is sampled after each sheet, the
/// most it came to kept. Each is printed <see cref="Runs"/> times and the median kept.
/// </para>
/// </summary>
[TestClass]
[TestCategory("Bench")]
[DoNotParallelize]
[NoCoverage("a measurement to read, not a check")]
public class PrintBench
{
    private const string Folder = "NEXAFLOW_PRINT_BENCH";
    private const string LongPdf = "NEXAFLOW_PRINT_PDF";

    /// <summary>How many times each document is printed; the median is kept.</summary>
    private const int Runs = 3;

    /// <summary>A letter sheet at 96 to the inch, less the edge a printer cannot print on.</summary>
    private static readonly LayoutSize Sheet = new(768, 1008);

    [TestMethod]
    public async Task WhatPrintingADocumentCosts()
    {
        var folder = Environment.GetEnvironmentVariable(Folder);
        if (string.IsNullOrWhiteSpace(folder)) { Assert.Inconclusive($"set {Folder} to a folder to write the run to"); return; }

        var documents = new List<Dictionary<string, object>>();

        var guide = Path.GetFullPath(Path.Combine(TestSampleData.Root, "..", "docs", "MarkdownSupport.md"));
        var markdown = File.ReadAllText(guide);
        documents.Add(Timed(Path.GetFileName(guide), () => new ContentPrint(Path.GetFileName(guide), ContentDocument.Of(markdown), AvaloniaStyles.Light, ContentLanguages.MarkdownLanguage)));

        if (Environment.GetEnvironmentVariable(LongPdf) is { Length: > 0 } pdf)
        {
            using var session = await PdfSessions.OpenedAsync(pdf);
            var inputs = new ContentInputs(PdfResources: session.Resources);

            // Printed cold: a version of the text nothing has shown, made afresh each time, so nothing worked out for one print serves the next.
            var text = session.Text.Current.ToString();
            documents.Add(Timed(Path.GetFileName(pdf), () => new ContentPrint(Path.GetFileName(pdf), ContentDocument.Of(text), AvaloniaStyles.Light, "pdf", inputs)));

            var printed = () => new ContentPrint(Path.GetFileName(pdf), session.Text.Current, AvaloniaStyles.Light, "pdf", inputs);

            // As the tab prints it: once the page has shown it, so what the document's reading keeps of all of it has been worked out already.
            UiThread.Run(() => new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "pdf", new SynchronizationContext())
                                   .Lay(session.Text.Current, AvaloniaStyles.Light, Sheet.Width, readOnly: true));
            documents.Add(Timed(Path.GetFileName(pdf) + " (shown)", printed));
        }

        var run = new Dictionary<string, object>
        {
            ["label"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_LABEL") ?? "",
            ["commit"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_COMMIT") ?? "",
#if DEBUG
            ["configuration"] = "Debug",
#else
            ["configuration"] = "Release",
#endif
            ["machine"] = Environment.MachineName,
            ["when"] = DateTimeOffset.Now.ToString("o"),
            ["runs"] = Runs,
            ["sheet"] = new Dictionary<string, object> { ["width"] = Sheet.Width, ["height"] = Sheet.Height },
            ["documents"] = documents,
        };

        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"print-bench-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(run, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine(file);
    }

    /// <summary>The document <paramref name="printable"/> makes, printed <see cref="Runs"/> times, each figure the median of them.</summary>
    private static Dictionary<string, object> Timed(string name, Func<IPrintable> printable)
    {
        var printed = new List<Printing>();

        // Every run on the one thread, since what paper is drawn with is made for the thread that first asks for it.
        UiThread.Run(() =>
        {
            for (var run = 0; run < Runs; run++)
            {
                Settle();
                printed.Add(Printed(printable()));
            }
        });

        return new Dictionary<string, object>
        {
            ["name"] = name,
            ["sheets"] = printed[0].Sheets,
            ["layMs"] = Median(printed.Select(print => print.LayMs)),
            ["firstSheetMs"] = Median(printed.Select(print => print.FirstMs)),
            ["allSheetsMs"] = Median(printed.Select(print => print.AllMs)),
            ["heldMb"] = Median(printed.Select(print => print.HeldMb)),
        };
    }

    /// <summary>
    /// What printing <paramref name="work"/> once cost: laid for <see cref="Sheet"/>, then every sheet painted, as a printer takes them — and the
    /// most it held, measured once what was let go of has been collected, every few sheets, with the clock stopped while it is.
    /// </summary>
    private static Printing Printed(IPrintable work)
    {
        var before = Held();
        var clock = Stopwatch.StartNew();

        using var sheets = work.LayAsync(new PrintSheet(Sheet, 600), AvaloniaMedium.OnThisThread, CancellationToken.None).GetAwaiter().GetResult()
                           ?? throw new AssertFailedException($"{work.Title} has nothing to print");
        var lay = clock.Elapsed.TotalMilliseconds;

        // Written as the printer is handed it — every sheet painted into an XPS document, on the thread Avalonia draws on — into nowhere.
        var taken = new SheetsTaken(sheets, clock, before);
        var page = new PrintedPage(Sheet, new LayoutRect(0, 0, Sheet.Width, Sheet.Height));
        Dispatcher.UIThread.InvokeAsync(() => XpsSheets.WriteAsync(taken, page, 600, Stream.Null, CancellationToken.None)).GetAwaiter().GetResult();
        taken.Painted(sheets.Count - 1);

        return new Printing(sheets.Count, lay, taken.First, clock.Elapsed.TotalMilliseconds, taken.MostHeld / (1024.0 * 1024.0));
    }

    /// <summary>
    /// <paramref name="sheets"/> as the printer takes them, watched: a sheet asked for means the one before it is painted, so the clock reads
    /// when the first was, and what is held is measured every few sheets — with the clock stopped while it is.
    /// </summary>
    private sealed class SheetsTaken(IPrintedSheets sheets, Stopwatch clock, long before) : IPrintedSheets
    {
        public int Count => sheets.Count;

        public LayoutInk Ink => sheets.Ink;

        /// <summary>When the first sheet was painted, in milliseconds since the work began.</summary>
        public double First { get; private set; }

        /// <summary>The most the print held, past what was held before it.</summary>
        public long MostHeld { get; private set; }

        public ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct)
        {
            if (index > 0) Painted(index - 1);
            return sheets.SheetAsync(index, ct);
        }

        /// <summary>Sheet <paramref name="index"/> is painted.</summary>
        public void Painted(int index)
        {
            if (index == 0) First = clock.Elapsed.TotalMilliseconds;
            if (index % HeldEvery != 0 && index != sheets.Count - 1) return;

            clock.Stop();
            MostHeld = Math.Max(MostHeld, Held() - before);
            clock.Start();
        }

        /// <summary>The sheets are their caller's to let go of.</summary>
        public void Dispose() { }
    }

    /// <summary>How many sheets go between two measures of what is held.</summary>
    private const int HeldEvery = 16;

    /// <summary>What is held now, once everything let go of is collected.</summary>
    private static long Held()
    {
        Settle();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    /// <summary>Lets go of what the last print held, so each is measured from the same place.</summary>
    private static void Settle()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return Math.Round(sorted[sorted.Length / 2], 1);
    }

    /// <summary>What one print cost: how many sheets, the milliseconds to lay them, to paint the first and to paint the last, and the most it held.</summary>
    private readonly record struct Printing(int Sheets, double LayMs, double FirstMs, double AllMs, double HeldMb);
}
