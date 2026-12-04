using System.Diagnostics;
using System.IO;
using System.Text.Json;

using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Tests.Features.Pdf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Visuals.Text.Printing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;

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
        documents.Add(Timed(Path.GetFileName(guide), () => new ContentPrint(Path.GetFileName(guide), ContentDocument.Of(markdown), WpfStyles.Light)));

        if (Environment.GetEnvironmentVariable(LongPdf) is { Length: > 0 } pdf)
        {
            using var session = await PdfSessions.OpenedAsync(pdf);
            var inputs = new ContentInputs(PdfResources: session.Resources);

            // Printed cold: a version of the text nothing has shown, made afresh each time, so nothing worked out for one print serves the next.
            var text = session.Text.Current.ToString();
            documents.Add(Timed(Path.GetFileName(pdf), () => new ContentPrint(Path.GetFileName(pdf), ContentDocument.Of(text), WpfStyles.Light, inputs, "pdf")));

            var printed = () => new ContentPrint(Path.GetFileName(pdf), session.Text.Current, WpfStyles.Light, inputs, "pdf");

            // As the tab prints it: once the page has shown it, so what the document's reading keeps of all of it has been worked out already.
            UiThread.Run(() => new ContentEngine(WpfMedium.OnThisThread, WpfStyles.Light, new SynchronizationContext())
                                   .Lay("pdf", EditState.For(session.Text.Current), WpfStyles.Light, Sheet.Width, readOnly: true));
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
        var held = 0L;
        var clock = Stopwatch.StartNew();

        using var sheets = work.LayAsync(new PrintSheet(Sheet, 600), WpfMedium.OnThisThread, CancellationToken.None).GetAwaiter().GetResult()
                           ?? throw new AssertFailedException($"{work.Title} has nothing to print");
        var lay = clock.Elapsed.TotalMilliseconds;

        var paper = new SheetPaginator(sheets, Sheet, CancellationToken.None);
        var first = 0.0;

        for (var index = 0; index < sheets.Count; index++)
        {
            using (paper.GetPage(index))
            {
                if (index == 0) first = clock.Elapsed.TotalMilliseconds;
            }

            if (index % HeldEvery != 0 && index != sheets.Count - 1) continue;

            clock.Stop();
            held = Math.Max(held, Held() - before);
            clock.Start();
        }

        return new Printing(sheets.Count, lay, first, clock.Elapsed.TotalMilliseconds, held / (1024.0 * 1024.0));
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
