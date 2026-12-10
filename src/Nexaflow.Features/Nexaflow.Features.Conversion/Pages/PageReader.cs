using System.Diagnostics;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Markdown.Mermaid;

namespace Nexaflow.Features.Conversion.Pages;

/// <summary>How far a reading has got: the page it is on, of how many, the document so far, how long it has spent reading — its
/// pauses left out — and the figure the workspace's image model is drawing again as a diagram, while it is.</summary>
public sealed record PagesSoFar(int Page, int Pages, string Markdown, TimeSpan Reading, int? DrawingFigure = null);

/// <summary>A figure shown to the image model, by its number and its file, and what became of it (<see cref="DiagramVerdict"/>).</summary>
public sealed record FigureDrawing(int Figure, string File, DiagramVerdict Verdict);

/// <summary>
/// Pages of writing — pictures of them — read into one Markdown document (<see cref="PageMarkdown"/>). Each page is read by
/// <see cref="IPageReading"/>, its blocks shown as they come; each figure is cut from its page at the page's own resolution and
/// saved beside the document, then — where the workspace's AI and the platform's diagrams are both given — shown to the image
/// model to be drawn again as a Mermaid diagram of its kind (<see cref="DiagramDrawing"/>). A figure is cut whole — the parts the
/// reading finds inside it are its own (<see cref="PageFigures.Whole"/>) — and described by its caption. A drawing shown to hold
/// what the picture does replaces it, the picture linked under it; any other figure stays one.
/// <para>
/// A reading for a job pauses with it: the pages read whole, and their figures, stay; the pages under way are let go, and read
/// again from the first of them once the job resumes.
/// </para>
/// </summary>
[LocalDiskOnly("page pictures and the figures cut from them, in the reading's own folder in the app's cache")]
public sealed class PageReader(IPageReading reading, IPictureDecoder pictures, IAIService? ai, IDiagramPictures? diagrams)
{
    private readonly Lock _gate = new();

    /// <summary>Each page's blocks, as far as they are read.</summary>
    private List<IReadOnlyList<PageBlock>> _read = [];

    /// <summary>The Markdown each figure cut so far stands as, by its page and block.</summary>
    private readonly Dictionary<(int Page, int Block), string> _drawn = [];

    private readonly List<FigureDrawing> _drawings = [];

    /// <summary>How many pages, from the first, are read whole with their figures cut.</summary>
    private int _front;

    /// <summary>How many figures are cut so far.</summary>
    private int _figures;

    private string _figuresLink = "";
    private IProgress<PagesSoFar>? _written;
    private readonly Stopwatch _clock = new();

    /// <summary>The pages read whole so far as Markdown — what a paused reading has to show.</summary>
    public string SoFar()
    {
        lock (_gate) return Written(_front);
    }

    /// <summary>
    /// Reads <paramref name="source"/>'s pages into Markdown, as many at once as page reading reads fastest
    /// (<see cref="IPageReading.PagesAtOnce"/>), each page's picture asked for when its reading begins and let go once its figures
    /// are cut, its figures written to <paramref name="figures"/> and linked as <paramref name="figuresLink"/>/<c>figure-N.png</c>,
    /// numbered in page order. The document so far is reported as each page is begun and after each block and each figure, with the
    /// first page still being read — the pages after it are left out of it until it is done, so the document grows in order; the
    /// whole comes back with each page's own text beside it, and what became of each figure the image model was shown. A page whose
    /// picture cannot be made is read as blank, so every page keeps its place. Read for <paramref name="run"/>, it pauses with it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Page reading is not ready here, or a page could not be read.</exception>
    public async Task<(PagesRead Read, IReadOnlyList<FigureDrawing> Drawings)> ReadAsync(PagePictures source, string figures, string figuresLink,
                                                                                       IProgress<PagesSoFar>? written, IJobRun? run, CancellationToken stop)
    {
        lock (_gate)
        {
            _read = [.. Enumerable.Range(0, source.Pages).Select(_ => (IReadOnlyList<PageBlock>)[])];
            _drawn.Clear();
            _drawings.Clear();
            _front = _figures = 0;
            _figuresLink = figuresLink;
            _written = written;
        }

        while (true)
        {
            if (run is not null) await run.WhileRunningAsync(stop);
            using var going = CancellationTokenSource.CreateLinkedTokenSource(stop, run?.Pausing ?? CancellationToken.None);
            _clock.Start();
            try
            {
                await ReadOnAsync(source, figures, going.Token);
                break;
            }
            catch (Exception) when (run is not null && going.IsCancellationRequested && !stop.IsCancellationRequested)
            {
                // Paused: the pages read whole stay, and those under way are read again once it resumes.
            }
            finally
            {
                _clock.Stop();
            }
        }

        lock (_gate)
            return (new PagesRead(Written(source.Pages), [.. _read.Select(blocks => PageMarkdown.Write([blocks], (_, _) => null))]), [.. _drawings]);
    }

    /// <summary>Reads on from the first page not read whole, to the last.</summary>
    private async Task ReadOnAsync(PagePictures source, string figures, CancellationToken ct)
    {
        int start;
        lock (_gate)
        {
            start = _front;
            for (int p = start; p < source.Pages; p++) _read[p] = [];
        }

        async Task<string?> Read(int p, CancellationToken stop)
        {
            if (await source.Picture(p, stop) is not { } picture) return null;
            try
            {
                // Each block shown as it is read; the page is what the reading gives back whole.
                var shown = new List<PageBlock>();
                lock (_gate) _read[p] = shown;
                var blocks = await reading.ReadPageAsync(picture, new Shown(block =>
                {
                    bool first;
                    lock (_gate)
                    {
                        shown.Add(block);
                        first = p == _front;
                    }
                    if (first) Report(source.Pages);
                }), stop);
                lock (_gate) _read[p] = PageFigures.Whole(blocks);
                return picture;
            }
            catch
            {
                Delete(picture);
                throw;
            }
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var inFlight = new Queue<Task<string?>>();
        int begun = start, atOnce = Math.Max(1, reading.PagesAtOnce);
        try
        {
            for (int p = start; p < source.Pages; p++)
            {
                while (begun < source.Pages && begun < p + atOnce) inFlight.Enqueue(Read(begun++, stop.Token));
                Report(source.Pages);
                string? picture = await inFlight.Dequeue();
                int figuresBefore;
                lock (_gate) figuresBefore = _figures;
                try
                {
                    if (picture is not null) await CutFiguresAsync(p, picture, figures, source.Pages, ct);
                }
                catch
                {
                    // A page stopped part-way through its figures is cut again from its first.
                    lock (_gate)
                    {
                        _figures = figuresBefore;
                        foreach (var at in _drawn.Keys.Where(at => at.Page == p).ToList()) _drawn.Remove(at);
                        _drawings.RemoveAll(drawing => drawing.Figure > figuresBefore);
                    }
                    throw;
                }
                finally
                {
                    if (picture is not null) Delete(picture);
                }
                lock (_gate) _front = p + 1;
            }
        }
        finally
        {
            // Stopped, paused or failed part-way: the pages still being read are stopped too, and their pictures let go.
            stop.Cancel();
            while (inFlight.TryDequeue(out var left))
            {
                try { if (await left is { } picture) Delete(picture); }
                catch (Exception) { }
            }
        }
    }

    private async Task CutFiguresAsync(int p, string picture, string figures, int pages, CancellationToken ct)
    {
        IReadOnlyList<PageBlock> blocks;
        lock (_gate) blocks = _read[p];
        var figureBlocks = blocks.Select((block, at) => (block, at)).Where(f => f.block.Kind == PageBlockKind.Figure).ToList();
        if (figureBlocks.Count == 0) return;
        Directory.CreateDirectory(figures);
        var cut = await Task.Run(() => PageFigures.Cut(pictures, picture, [.. figureBlocks.Select(f => f.block)]), ct);
        for (int f = 0; f < figureBlocks.Count; f++)
        {
            if (cut[f] is not { } png) continue;
            int number;
            string link;
            lock (_gate)
            {
                number = ++_figures;
                link = _figuresLink;
            }
            string name = $"figure-{number}.png";
            await File.WriteAllBytesAsync(Path.Combine(figures, name), png, ct);
            var at = (p, figureBlocks[f].at);

            // Described by its caption where it has one, so a reader who cannot see it — and a translation — has its words.
            string described = PageFigures.CaptionOf(blocks, figureBlocks[f].at) is { } caption ? PageMarkdown.Described(caption) : $"figure {number}";
            lock (_gate) _drawn[at] = $"![{described}]({link}/{name})";
            if (ai is null || diagrams is null)
            {
                Report(pages);
                continue;
            }

            // The picture shows while the image model draws it again; a drawing shown to hold what the picture does takes its
            // place, the picture linked under it so nothing of it is lost.
            Report(pages, number);
            var verdict = await DiagramDrawing.DrawAsync(ai, diagrams, png, ct);
            lock (_gate)
            {
                _drawings.Add(new FigureDrawing(number, name, verdict));
                if (verdict.Diagram is { } diagram) _drawn[at] = "```mermaid\n" + diagram + "\n```\n\n" + $"[{name}]({link}/{name})";
            }
            Report(pages);
        }
    }

    /// <summary>The pages from the first still being read, and up to it: those after it wait their turn to be shown.</summary>
    private void Report(int pages, int? drawing = null)
    {
        PagesSoFar so;
        IProgress<PagesSoFar>? written;
        lock (_gate)
        {
            written = _written;
            if (written is null) return;
            so = new PagesSoFar(Math.Min(_front + 1, pages), pages, Written(_front + 1), _clock.Elapsed, drawing);
        }
        written.Report(so);
    }

    /// <summary>The first <paramref name="count"/> pages as Markdown, each figure as it stands so far. Under the gate.</summary>
    private string Written(int count) => PageMarkdown.Write([.. _read.Take(count)], (p, b) => _drawn.GetValueOrDefault((p, b)));

    private static void Delete(string picture)
    {
        try { File.Delete(picture); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Each block as it is read, on the reading's own thread and in order.</summary>
    private sealed class Shown(Action<PageBlock> show) : IProgress<PageBlock>
    {
        public void Report(PageBlock value) => show(value);
    }
}
