using Nexaflow.IO.Common;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// Every page of a corpus of real PDFs, opened as its tab opens it and drawn by the engine with every picture it draws, and
/// tallied: what failed to open, what threw out of a page instead of being kept as an omission, what pages drew that the engine
/// left out, and how long pages took.
/// <para>
/// Opt-in and local: <c>NEXAFLOW_PDF_CORPUS</c> points at a folder of PDFs (searched recursively), and the report goes
/// beside it in <c>pdf-sweep\</c>, not into the repository. <c>NEXAFLOW_PDF_CORPUS_LIMIT</c> reads only the first that
/// many files, in path order, for a quick pass.
/// </para>
/// <para>
/// The one thing that fails it is an exception escaping a page drawn: damaged content is the engine's to keep as
/// <see cref="PdfOmissionKind.DamagedContent"/>, so an escape is a bug in the drawing, never in the document.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("opt-in sweep over an external corpus of real PDFs")]
public class PdfCorpusSweepTests
{
    /// <summary>How long one file may take before it is given up on and counted as a timeout.</summary>
    private static readonly TimeSpan FileBudget = TimeSpan.FromSeconds(90);

    [TestMethod]
    public async Task EveryPageOfTheCorpusDraws_WithNothingEscapingTheEngine()
    {
        if (Environment.GetEnvironmentVariable("NEXAFLOW_PDF_CORPUS") is not { Length: > 0 } corpus)
        {
            Assert.Inconclusive("NEXAFLOW_PDF_CORPUS names no corpus of PDFs on this machine.");
            return;
        }

        var files = Directory.EnumerateFiles(corpus, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        if (int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_PDF_CORPUS_LIMIT"), out var limit) && limit > 0)
            files = files.Take(limit).ToList();

        var clock = Stopwatch.StartNew();
        var results = new ConcurrentBag<FileResult>();
        await Parallel.ForEachAsync(files, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            async (file, _) => results.Add(await ReadAsync(file)));

        var report = Report(results.OrderBy(r => r.Path, StringComparer.Ordinal).ToList(), corpus, clock.Elapsed);
        var folder = Directory.CreateDirectory(Path.Combine(corpus, "pdf-sweep")).FullName;
        File.WriteAllText(Path.Combine(folder, "report.txt"), report);

        var escaped = results.Where(r => r.Escaped.Count > 0).ToList();
        if (escaped.Count > 0)
            Assert.Fail($"{escaped.Sum(r => r.Escaped.Count)} page draw(s) in {escaped.Count} file(s) threw out of the "
                        + $"engine. Report: {Path.Combine(folder, "report.txt")}\n"
                        + string.Join('\n', escaped.Take(10).Select(r => $"  {r.Path}: {r.Escaped[0]}")));
    }

    private static async Task<FileResult> ReadAsync(string path)
    {
        var result = new FileResult(path);
        using var budget = new CancellationTokenSource(FileBudget);
        try
        {
            using var session = new PdfDocumentSession(path, VirtualFileSystem.Instance);
            if (!await session.OpenAsync(budget.Token))
            {
                result.Unopenable = true;
                return result;
            }

            var pages = session.Pages;
            result.Pages = pages.Count;

            for (var index = 0; index < pages.Count; index++)
            {
                var clock = Stopwatch.StartNew();
                try
                {
                    var page = await PdfSessions.DrawnAsync(session, index, budget.Token);
                    result.PageTimes.Add(clock.Elapsed.TotalMilliseconds);
                    result.Drawn += Count(page.Drawing.Content);
                    result.TextLength += page.Lines.Sum(static line => line.Sum(static piece => piece.Says.Length));
                    result.Omissions.AddRange(page.Drawing.Omissions);
                    if (page.Drawing.Size != pages.Size(index)) result.SizeMismatches++;
                }
                // The budget is spent waiting for a page's pictures, and whatever a draw throws once it has run out is the
                // budget's, not the drawing's.
                catch (Exception) when (budget.IsCancellationRequested)
                {
                    result.TimedOut = true;
                    break;
                }
                catch (Exception ex)
                {
                    result.Escaped.Add($"page {index + 1}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        catch (Exception) when (budget.IsCancellationRequested)
        {
            result.TimedOut = true;
        }
        catch (Exception ex)
        {
            result.Escaped.Add($"document: {ex.GetType().Name}: {ex.Message}");
        }

        return result;
    }

    /// <summary>Everything a drawing holds, itself among them.</summary>
    private static int Count(PdfDrawing drawing)
    {
        var count = 1;
        foreach (var child in drawing.Children)
            count += child is PdfDrawing nested ? Count(nested) : 1;
        return count;
    }

    private static string Report(List<FileResult> results, string corpus, TimeSpan elapsed)
    {
        var text = new StringBuilder();
        var opened = results.Where(r => !r.Unopenable).ToList();
        var times = opened.SelectMany(r => r.PageTimes).Order().ToList();

        text.AppendLine($"PDF corpus sweep — {corpus}");
        text.AppendLine($"{results.Count} file(s) in {elapsed.TotalMinutes:F1} min");
        text.AppendLine($"  opened      {opened.Count}");
        text.AppendLine($"  unopenable  {results.Count(r => r.Unopenable)}");
        text.AppendLine($"  timed out   {results.Count(r => r.TimedOut)}");
        text.AppendLine($"  escaped     {results.Count(r => r.Escaped.Count > 0)} file(s), {results.Sum(r => r.Escaped.Count)} draw(s)");
        text.AppendLine($"  pages drawn {times.Count} of {opened.Sum(r => r.Pages)}; drawn at another size than shown on {opened.Sum(r => r.SizeMismatches)}");
        text.AppendLine($"  drawn       {opened.Sum(r => (long)r.Drawn)} piece(s); words {opened.Sum(r => (long)r.TextLength)} chars");
        if (times.Count > 0)
            text.AppendLine($"  page ms     p50 {Percentile(times, 0.5):F1}  p95 {Percentile(times, 0.95):F1}  p99 {Percentile(times, 0.99):F1}  max {times[^1]:F0}");

        text.AppendLine();
        text.AppendLine("Left out — kind: files (pages' reports), commonest details");
        foreach (var kind in opened.SelectMany(r => r.Omissions.Select(u => (r.Path, u))).GroupBy(x => x.u.Kind)
                     .OrderByDescending(g => g.Select(x => x.Path).Distinct().Count()))
        {
            text.AppendLine($"  {kind.Key}: {kind.Select(x => x.Path).Distinct().Count()} ({kind.Count()})");
            foreach (var detail in kind.GroupBy(x => Shorten(x.u.Detail)).OrderByDescending(g => g.Count()).Take(8))
                text.AppendLine($"      {detail.Count(),6}  {detail.Key}  e.g. {Path.GetFileName(detail.First().Path)}");
        }

        text.AppendLine();
        text.AppendLine("Escaped");
        foreach (var r in results.Where(r => r.Escaped.Count > 0).Take(200))
            text.AppendLine($"  {r.Path}: {r.Escaped[0]}{(r.Escaped.Count > 1 ? $" (+{r.Escaped.Count - 1})" : "")}");

        text.AppendLine();
        text.AppendLine("Slowest files (total page ms)");
        foreach (var r in opened.OrderByDescending(r => r.PageTimes.Sum()).Take(25))
            text.AppendLine($"  {r.PageTimes.Sum(),9:F0}  {r.Pages,5} p  {r.Path}");

        text.AppendLine();
        text.AppendLine("Timed out");
        foreach (var r in results.Where(r => r.TimedOut).Take(100)) text.AppendLine($"  {r.Path}");

        return text.ToString();
    }

    private static double Percentile(List<double> sorted, double p) => sorted[(int)Math.Min(sorted.Count - 1, p * sorted.Count)];

    private static string Shorten(string detail) => detail.Length <= 100 ? detail : detail[..100] + "…";

    private sealed class FileResult(string path)
    {
        public string Path { get; } = path;
        public bool Unopenable { get; set; }
        public bool TimedOut { get; set; }
        public int Pages { get; set; }
        public int Drawn { get; set; }
        public int TextLength { get; set; }
        public int SizeMismatches { get; set; }
        public List<double> PageTimes { get; } = [];
        public List<PdfOmission> Omissions { get; } = [];
        public List<string> Escaped { get; } = [];
    }
}
