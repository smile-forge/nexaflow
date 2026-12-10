using System.IO;
using System.Text.RegularExpressions;
using SkiaSharp;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.Features.Conversion;
using Nexaflow.Features.Conversion.Pages;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using NSubstitute;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.IO.Native;

namespace Nexaflow.Tests.Features.Conversion;

/// <summary>
/// Pictured pages converted to Markdown as the workspace's job: read once and kept — the assistant's text found among the readings
/// too — their pictures let go; a draft opened in the Markdown editor beside the page that asked while it is open, holding only the
/// figures its text shows and leading back to its source. Paused, the pages under way are let go and read again on resuming, and
/// what was read whole opens as a draft of its own; deleted, what it read goes. It lets go of what the pages held once it ends.
/// </summary>
[TestClass]
[CoversNode("page-reading")]
public partial class PagesToMarkdownTests
{
    private string _dir = "";

    [TestInitialize]
    public void Make() => _dir = TestTemp.CreateSubdirectory("nexaflow-conversion-").FullName;

    [TestCleanup]
    public void Clean()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    /// <summary>A shell running what it is handed at once, its tabs <paramref name="open"/>.</summary>
    private static IShellServices Shell(params Page[] open)
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        shell.GetOpenTabs().Returns(open);
        return shell;
    }

    private PageReadings Readings() => new(Path.Combine(_dir, "readings"));

    /// <summary>The figures' pages read as the app reads them, by the OS's own codecs.</summary>
    private static readonly IPictureDecoder Pictures = NativeSystem.ForThisMachine().Pictures;

    /// <summary>Pages to Markdown keeping its readings and making its drafts in the test folder, never the app's own.</summary>
    private PagesToMarkdown Conversion(IPageReading reading, IAIService? ai, IShellServices shell, PageReadings? readings = null) =>
        new(shell, ai ?? Substitute.For<IAIService>(), readings ?? Readings(), Pictures, new AvaloniaDiagramPictures(), reading, Path.Combine(_dir, "drafts"));

    private static IPageReading Reading(ToolModelsState state, params PageBlock[] blocks)
    {
        var reading = Substitute.For<IPageReading>();
        reading.State.Returns(state);
        reading.ModelsVersion.Returns("test-1");
        if (blocks.Length == 0)
            blocks = [new PageBlock(PageBlockKind.Title, 0.1, 0.1, 0.9, 0.15, "1. Introduction"),
                      new PageBlock(PageBlockKind.Text, 0.1, 0.2, 0.9, 0.4, "We read pages.")];
        reading.ReadPageAsync(Arg.Any<string>(), Arg.Any<IProgress<PageBlock>?>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            foreach (var block in blocks) call.Arg<IProgress<PageBlock>?>()?.Report(block);
            return Task.FromResult<IReadOnlyList<PageBlock>>(blocks);
        });
        return reading;
    }

    /// <summary>
    /// Pages from <c>scan.png</c> in the test folder: one white picture each time one is asked for — its file named by its page, so
    /// a reading can tell which it reads — noted in <paramref name="made"/>.
    /// </summary>
    private PagePictures Scan(List<string> made, string? key = null) => new(
        key ?? Guid.NewGuid().ToString(), Path.Combine(_dir, "scan.png"), 1, (at, _) =>
        {
            string page = Path.Combine(_dir, $"page-{at + 1}-{Guid.NewGuid():N}.png");
            using (var blank = new SKBitmap(200, 200))
            using (var file = File.Create(page))
            {
                blank.Erase(SKColors.White);
                blank.Encode(file, SKEncodedImageFormat.Png, 100);
            }
            lock (made) made.Add(page);
            return Task.FromResult<string?>(page);
        },
        "Images", new Dictionary<string, string> { ["paths"] = Path.Combine(_dir, "scan.png") });

    /// <summary>The page a picture made by <see cref="Scan"/> is of.</summary>
    private static int PageOf(string picture) => int.Parse(PageNumber().Match(Path.GetFileName(picture)).Groups[1].Value);

    [GeneratedRegex(@"^page-(\d+)-")]
    private static partial Regex PageNumber();

    [TestMethod]
    public async Task Pages_AreReadOnce_TheirTextKept_AndTheirPicturesLetGo()
    {
        var reading = Reading(ToolModelsState.Ready);
        var texts = new PageTexts(Readings(), Substitute.For<IAIService>(), Pictures, null, reading);
        var made = new List<string>();
        string key = Guid.NewGuid().ToString();

        var first = await texts.ReadAsync(Scan(made, key), CancellationToken.None);
        var again = await texts.ReadAsync(Scan(made, key), CancellationToken.None);

        Assert.AreEqual("## 1. Introduction\n\nWe read pages.\n", first.Markdown);
        Assert.AreEqual(first.Markdown, again.Markdown, "the kept reading, found again");
        CollectionAssert.AreEqual(first.Pages.ToList(), texts.Kept(Scan(made, key))!.ToList(), "each page's text kept");
        await reading.Received(1).ReadPageAsync(Arg.Any<string>(), Arg.Any<IProgress<PageBlock>?>(), Arg.Any<CancellationToken>());
        Assert.AreEqual(1, made.Count, "not read again");
        Assert.IsFalse(File.Exists(made.Single()), "the page's picture goes once it is read");
    }

    /// <summary>Pages read as many at once as page reading reads fastest — the later ones finishing first — are written in
    /// page order, their figures numbered in it; the document reported so far never shows a page before those ahead of it,
    /// and every page's picture goes once its figures are cut.</summary>
    [TestMethod]
    public async Task PagesReadAtOnce_AreWrittenInPageOrder_TheirFiguresNumberedSo()
    {
        const int pages = 7;
        int reading = 0, most = 0;
        var reader = Substitute.For<IPageReading>();
        reader.PagesAtOnce.Returns(3);
        reader.ReadPageAsync(Arg.Any<string>(), Arg.Any<IProgress<PageBlock>?>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            int page = PageOf(call.Arg<string>());
            int now = Interlocked.Increment(ref reading);
            lock (reader) most = Math.Max(most, now);
            IReadOnlyList<PageBlock> blocks = [new PageBlock(PageBlockKind.Text, 0.1, 0.1, 0.9, 0.2, $"Page {page}."),
                                               new PageBlock(PageBlockKind.Figure, 0.1, 0.3, 0.5, 0.6, "")];
            call.Arg<IProgress<PageBlock>?>()?.Report(blocks[0]);
            await Task.Delay((pages - page) * 15);
            call.Arg<IProgress<PageBlock>?>()?.Report(blocks[1]);
            Interlocked.Decrement(ref reading);
            return blocks;
        });
        var made = new List<string>();
        var scan = Scan(made) with { Pages = pages };
        var reports = new List<string>();

        var (read, _) = await new PageReader(reader, Pictures, null, null).ReadAsync(scan, Path.Combine(_dir, "figures"), "figures",
                                                                           new Collected(so => { lock (reports) reports.Add(so.Markdown); }), null, CancellationToken.None);

        Assert.AreEqual(3, most, "three pages read at once");
        Assert.AreEqual(string.Join("\n\n", Enumerable.Range(1, pages).Select(p => $"Page {p}.\n\n![figure {p}](figures/figure-{p}.png)")) + "\n", read.Markdown,
                        "the pages in order, each page's figure numbered as it stands");
        CollectionAssert.AreEqual(Enumerable.Range(1, pages).Select(p => $"Page {p}.\n").ToList(), read.Pages.ToList());
        foreach (var so in reports)
            for (int p = 2; p <= pages; p++)
                if (so.Contains($"Page {p}.")) StringAssert.Contains(so, $"Page {p - 1}.", "no page shows before the one ahead of it");
        Assert.AreEqual(pages, made.Count);
        Assert.IsFalse(made.Any(File.Exists), "every picture goes once its page's figures are cut");
    }

    /// <summary>Each report as it is made, on the thread that makes it.</summary>
    private sealed class Collected(Action<PagesSoFar> take) : IProgress<PagesSoFar>
    {
        public void Report(PagesSoFar value) => take(value);
    }

    [TestMethod]
    public async Task AConversion_OpensADraftBesideThePageThatAsked_HoldingOnlyTheFiguresItsTextShows_LeadingBackToItsSource()
    {
        var reading = Reading(ToolModelsState.Ready,
            new PageBlock(PageBlockKind.Figure, 0.1, 0.1, 0.5, 0.3, ""),
            new PageBlock(PageBlockKind.Caption, 0.1, 0.31, 0.5, 0.35, "Figure 1: A flow."),
            new PageBlock(PageBlockKind.Figure, 0.1, 0.5, 0.5, 0.7, ""),
            new PageBlock(PageBlockKind.Caption, 0.1, 0.71, 0.5, 0.75, "Figure 2: A photograph."));
        // The first figure a flowchart, drawn again with its labels and nothing found missing; the second a photograph.
        var kinds = new Queue<string>(["flowchart", "photograph"]);
        var ai = Substitute.For<IAIService>();
        ai.AskAboutPictureAsync(Arg.Any<string>(), Arg.Any<ContextImage>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult<string?>(
            call.Arg<string>() == DiagramDrawing.KindInstruction ? kinds.Dequeue()
          : call.Arg<string>() == DiagramDrawing.LabelsInstruction ? "Read\nWrite"
          : call.Arg<string>() == DiagramDrawing.DifferencesInstruction ? "NONE"
          : "```mermaid\nflowchart TD\n  A[Read] --> B[Write]\n```"));
        var caller = new Page();
        var shell = Shell(caller);
        Dictionary<string, string>? opened = null;
        shell.When(s => s.OpenTab("Markdown", Arg.Any<Dictionary<string, string>?>(), caller, true))
             .Do(call => opened = call.Arg<Dictionary<string, string>?>());
        var held = Substitute.For<IDisposable>();

        var job = Conversion(reading, ai, shell).Convert(Scan([]) with { Holding = held }, caller);
        await job.RunAsync(new Row(), CancellationToken.None);

        Assert.IsNotNull(opened, "the Markdown opens in the right-hand pane beside the source");
        string draft = opened!["path"];
        Assert.AreEqual("scan.md", Path.GetFileName(draft), "named after its source");
        Assert.IsTrue(DraftLocation.Holds(draft, Path.Combine(_dir, "drafts")), "a draft of its own where drafts are kept, out of the temp folder's clean-up");
        Assert.AreEqual(1, Directory.GetDirectories(Path.Combine(_dir, "readings")).Length, "the reading kept in the cache it was given");
        Assert.AreEqual(_dir, opened["draft"], "a draft, offered to be saved beside its source");
        string text = File.ReadAllText(draft);
        StringAssert.Contains(text, "```mermaid", "the diagram drawn again stands in its figure's place");
        StringAssert.Contains(text, "```\n\n[figure-1.png](scan.figures/figure-1.png)", "the picture it was drawn from linked under it");
        StringAssert.Contains(text, "![Figure 2: A photograph.](scan.figures/figure-2.png)", "a picture described by its caption");
        CollectionAssert.AreEquivalent(new[] { "figure-1.png", "figure-2.png" },
                                       Directory.GetFiles(Path.Combine(Path.GetDirectoryName(draft)!, "scan.figures")).Select(Path.GetFileName).ToArray(),
                                       "the figures its text shows or links to");
        Assert.AreEqual("Images", OriginBreadcrumbs.ParentCrumbFor(draft)?.TargetPageKind, "its crumbs lead back to the picture");
        OriginBreadcrumbs.Clear(draft);
        held.Received(1).Dispose();
    }

    [TestMethod]
    public async Task APageThatAskedAndIsGone_HasTheDraftOpenAsATabOfItsOwn()
    {
        var shell = Shell();
        var job = Conversion(Reading(ToolModelsState.Ready), null, shell).Convert(Scan([]), new Page());

        await job.RunAsync(new Row(), CancellationToken.None);

        shell.Received(1).OpenTab("Markdown", Arg.Any<Dictionary<string, string>?>());
    }

    [TestMethod]
    public async Task WherePageReadingCannotRun_OrIsNotHereYet_TheTextSaysSo()
    {
        var cannot = new PageTexts(Readings(), Substitute.For<IAIService>(), Pictures, null, Reading(ToolModelsState.Unavailable));
        var notYet = new PageTexts(Readings(), Substitute.For<IAIService>(), Pictures, null, Reading(ToolModelsState.NotDownloaded));

        var unavailable = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => cannot.ReadAsync(Scan([]), CancellationToken.None));
        var downloading = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => notYet.ReadAsync(Scan([]), CancellationToken.None));

        Assert.AreEqual(Str.Get("Conversion.Unavailable"), unavailable.Message);
        Assert.AreEqual(Str.Get("Conversion.NotReady"), downloading.Message);
        Assert.IsFalse(new PagesToMarkdown(Shell(), Substitute.For<IAIService>(), Readings(), Pictures, null, Reading(ToolModelsState.Unavailable)).Available);
    }

    /// <summary>
    /// Page reading that reads every page at once — but, while <paramref name="holding"/> says so, holds every page after the first
    /// until it is stopped — noting each page each time it begins one in <paramref name="begun"/>.
    /// </summary>
    private static IPageReading Holding(Func<bool> holding, List<int> begun)
    {
        var reading = Reading(ToolModelsState.Ready);
        reading.ReadPageAsync(Arg.Any<string>(), Arg.Any<IProgress<PageBlock>?>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            int page = PageOf(call.Arg<string>());
            lock (begun) begun.Add(page);
            if (page > 1 && holding()) await Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>());
            IReadOnlyList<PageBlock> blocks = [new PageBlock(PageBlockKind.Text, 0.1, 0.1, 0.9, 0.2, $"Page {page}.")];
            call.Arg<IProgress<PageBlock>?>()?.Report(blocks[0]);
            return blocks;
        });
        return reading;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.IsTrue(condition(), "the reading reached the point the test waits for");
    }

    /// <summary>
    /// Paused, a conversion lets go of the page under way and waits; what it read whole opens as a draft of its own, the page under
    /// way left out and nothing kept as the reading; resumed, it reads that page again and goes on to the end.
    /// </summary>
    [TestMethod]
    public async Task APausedConversion_OpensWhatItReadWhole_AndOnResumingReadsThePageItLetGoAgain()
    {
        var caller = new Page();
        var shell = Shell(caller);
        var drafts = new List<string>();
        shell.When(s => s.OpenTab("Markdown", Arg.Any<Dictionary<string, string>?>(), caller, true))
             .Do(call => { lock (drafts) drafts.Add(File.ReadAllText(call.Arg<Dictionary<string, string>?>()!["path"])); });
        bool holding = true;
        var begun = new List<int>();
        var readings = Readings();
        var row = new Row();
        var job = (IPauseViewableJob)Conversion(Holding(() => holding, begun), null, shell, readings).Convert(Scan([]) with { Pages = 3 }, caller);

        var running = job.RunAsync(row, CancellationToken.None);
        await UntilAsync(() => { lock (begun) return begun.Contains(2); });
        row.Pause();
        await Task.Delay(100);
        job.OpenSoFar();
        await UntilAsync(() => { lock (drafts) return drafts.Count == 1; });

        StringAssert.Contains(drafts[0], "Page 1.");
        Assert.IsFalse(drafts[0].Contains("Page 2."), "the page under way is left out");
        Assert.IsFalse(running.IsCompleted, "paused, it waits");

        holding = false;
        row.Resume();
        await running;

        Assert.AreEqual(2, begun.Count(page => page == 2), "the page let go is read again");
        Assert.AreEqual(1, begun.Count(page => page == 1), "the page read whole is not");
        StringAssert.Contains(drafts[^1], "Page 1.\n\nPage 2.\n\nPage 3.");
        Assert.AreEqual(1, Directory.GetDirectories(Path.Combine(_dir, "readings")).Length, "the whole reading kept once it is done");
    }

    /// <summary>Deleted while paused, a conversion opens nothing, keeps nothing of what it read, and lets go of what the pages held.</summary>
    [TestMethod]
    public async Task ADeletedConversion_OpensNothing_AndKeepsNothing()
    {
        var shell = Shell();
        var begun = new List<int>();
        var row = new Row();
        var held = Substitute.For<IDisposable>();
        using var stop = new CancellationTokenSource();
        var job = Conversion(Holding(() => true, begun), null, shell).Convert(Scan([]) with { Pages = 3, Holding = held }, null);

        var running = job.RunAsync(row, stop.Token);
        await UntilAsync(() => { lock (begun) return begun.Contains(2); });
        row.Pause();
        stop.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => running);
        shell.DidNotReceive().OpenTab(Arg.Any<string>(), Arg.Any<Dictionary<string, string>?>(), Arg.Any<Page?>(), Arg.Any<bool>());
        Assert.AreEqual(0, Directory.Exists(Path.Combine(_dir, "readings")) ? Directory.GetDirectories(Path.Combine(_dir, "readings")).Length : 0,
                        "what it read is let go");
        held.Received(1).Dispose();
    }

    /// <summary>How long a reading has left is the pace of the pages read so far, for each page still to read; it says
    /// nothing before a page is read, or once every page is.</summary>
    [TestMethod]
    public void TheTimeLeft_IsThePaceOfThePagesRead_ForThoseStillToRead()
    {
        Assert.AreEqual(TimeSpan.FromMinutes(4), PagesToMarkdownJob.TimeLeft(TimeSpan.FromMinutes(1), 2, 10));
        Assert.IsNull(PagesToMarkdownJob.TimeLeft(TimeSpan.FromSeconds(5), 0, 10), "no page read yet");
        Assert.IsNull(PagesToMarkdownJob.TimeLeft(TimeSpan.FromMinutes(3), 10, 10), "every page read");
    }

    /// <summary>A job's row as a test holds it: what the job says, and a pause the test asks for.</summary>
    private sealed class Row : IJobRun
    {
        private CancellationTokenSource _pausing = new();
        private TaskCompletionSource? _resumed;

        public List<string?> Told { get; } = [];

        public void Tell(string? detail)
        {
            lock (Told) Told.Add(detail);
        }

        public CancellationToken Pausing => _pausing.Token;

        public Task WhileRunningAsync(CancellationToken stop) => _resumed?.Task.WaitAsync(stop) ?? Task.CompletedTask;

        public void Pause()
        {
            _resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _pausing.Cancel();
        }

        public void Resume()
        {
            var resumed = _resumed;
            _pausing = new CancellationTokenSource();
            _resumed = null;
            resumed?.SetResult();
        }
    }
}
