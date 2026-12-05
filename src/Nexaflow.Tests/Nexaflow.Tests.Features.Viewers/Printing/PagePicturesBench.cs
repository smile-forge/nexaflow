using System.Diagnostics;
using System.IO;
using System.Text.Json;

using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Tests.Features.Pdf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Printing;

/// <summary>
/// What a PDF's pages cost as pictures of themselves, as the Pages tab, the margins and page reading ask for them — run by hand, to see
/// whether a change to how a page is pictured moved it.
///
/// <para>
/// Opt-in: set <c>NEXAFLOW_PAGE_PICTURES_BENCH</c> to a folder and each run writes one <c>page-pictures-bench-*.json</c> there; set
/// <c>NEXAFLOW_PAGE_PICTURES_PDF</c> to the PDFs to picture, separated by <c>;</c>. A timing is a comparison, not an absolute: runs are only
/// compared on one machine, in one configuration.
/// </para>
/// <para>
/// Each document is opened afresh for each run, as its tab opens it, and pictured as the tab pictures it: the first
/// <see cref="Strip"/> pages one after another at a thumbnail's width, the content box of the first <see cref="Scanned"/> as the margins
/// find it, the first page at the width the assistant looks at, and the first page as page reading reads it. Each is timed
/// <see cref="Runs"/> times and the median kept.
/// </para>
/// </summary>
[TestClass]
[TestCategory("Bench")]
[DoNotParallelize]
[NoCoverage("a measurement to read, not a check")]
public class PagePicturesBench
{
    private const string Folder = "NEXAFLOW_PAGE_PICTURES_BENCH";
    private const string Documents = "NEXAFLOW_PAGE_PICTURES_PDF";

    private const int Runs = 3;

    /// <summary>How many pages the strip of thumbnails holds.</summary>
    private const int Strip = 30;

    /// <summary>How many pages the margins look for content on.</summary>
    private const int Scanned = 20;

    /// <summary>A thumbnail's width at one and a half times the standard density.</summary>
    private const int ThumbnailWidth = 180;

    /// <summary>The width the assistant looks at a page in.</summary>
    private const int LookWidth = 1600;

    [TestMethod]
    public async Task WhatAPageCostsAsAPictureOfItself()
    {
        var folder = Environment.GetEnvironmentVariable(Folder);
        if (string.IsNullOrWhiteSpace(folder)) { Assert.Inconclusive($"set {Folder} to a folder to write the run to"); return; }
        if (Environment.GetEnvironmentVariable(Documents) is not { Length: > 0 } documents) { Assert.Inconclusive($"set {Documents} to the PDFs to picture"); return; }

        var rows = new List<Dictionary<string, object>>();
        foreach (var path in documents.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            rows.Add(await TimedAsync(path));

        var run = new Dictionary<string, object>
        {
            ["label"] = Environment.GetEnvironmentVariable("NEXAFLOW_BENCH_LABEL") ?? "",
#if DEBUG
            ["configuration"] = "Debug",
#else
            ["configuration"] = "Release",
#endif
            ["machine"] = Environment.MachineName,
            ["when"] = DateTimeOffset.Now.ToString("o"),
            ["runs"] = Runs,
            ["documents"] = rows,
        };

        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"page-pictures-bench-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(run, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(file);
    }

    /// <summary>The document at <paramref name="path"/>, opened and pictured <see cref="Runs"/> times, each figure the median.</summary>
    private static async Task<Dictionary<string, object>> TimedAsync(string path)
    {
        var timings = new List<(double First, double Strip, double Content, double Look, double Reading)>();
        var pages = 0;

        for (var run = 0; run < Runs; run++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();

            using var session = await PdfSessions.OpenedAsync(path);
            pages = session.PageCount;

            var clock = Stopwatch.StartNew();
            var first = 0.0;
            for (var index = 0; index < Math.Min(Strip, pages); index++)
            {
                await ThumbnailAsync(session, index, ThumbnailWidth);
                if (index == 0) first = clock.Elapsed.TotalMilliseconds;
            }

            var strip = clock.Elapsed.TotalMilliseconds;

            clock.Restart();
            for (var index = 0; index < Math.Min(Scanned, pages); index++) await ContentAsync(session, index);
            var content = clock.Elapsed.TotalMilliseconds;

            clock.Restart();
            await LookAsync(session, 0, LookWidth);
            var look = clock.Elapsed.TotalMilliseconds;

            clock.Restart();
            if (await ReadingAsync(session, 1) is { } picture) File.Delete(picture);
            var reading = clock.Elapsed.TotalMilliseconds;

            timings.Add((first, strip, content, look, reading));
        }

        return new Dictionary<string, object>
        {
            ["name"] = Path.GetFileName(path),
            ["pages"] = pages,
            ["firstThumbnailMs"] = Median(timings.Select(timing => timing.First)),
            ["stripMs"] = Median(timings.Select(timing => timing.Strip)),
            ["contentMs"] = Median(timings.Select(timing => timing.Content)),
            ["lookMs"] = Median(timings.Select(timing => timing.Look)),
            ["readingMs"] = Median(timings.Select(timing => timing.Reading)),
        };
    }

    // ── The page pictured as each of its askers asks ─────────────────────────

    private static Task ThumbnailAsync(PdfDocumentSession session, int index, int width) =>
        PdfPagePainter.PaintedAsync(session, session.Pages, index, width, CancellationToken.None);

    private static Task ContentAsync(PdfDocumentSession session, int index) =>
        PdfPageContent.FindAsync(session, session.Pages, index, CancellationToken.None);

    private static Task LookAsync(PdfDocumentSession session, int index, int width) =>
        PdfPagePainter.PngAsync(session, session.Pages, index, width, CancellationToken.None);

    private static Task<string?> ReadingAsync(PdfDocumentSession session, int number) =>
        new PdfPagePictures(session, session.Pages, session.Document, []).PictureAsync(number, CancellationToken.None);

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return Math.Round(sorted[sorted.Length / 2], 1);
    }
}
