using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.Features.Conversion.Pages;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Packaging;

namespace Nexaflow.Features.Conversion;

/// <summary>
/// Pictured pages converting to Markdown, as the workspace's job: found read before, or read now and kept, saying how far it has
/// got and about how long the rest should take, then opened as a draft beside the page that asked — or as a tab of its own once
/// that page is gone. Paused, the pages under way are let go and read again once it resumes; what has been read whole opens as a
/// draft of its own, never kept as the reading. Stopped or deleted, what it read is let go.
/// </summary>
[LocalDiskOnly(PageReadings.Here + ", and drafts in the app's drafts folder")]
internal sealed class PagesToMarkdownJob(PagePictures pages, Page? caller, IPageReading reading, IAIService ai, IPictureDecoder pictures, IDiagramPictures? diagrams,
                                         PageReadings readings, IShellServices shell, string? drafts) : IPauseViewableJob
{
    /// <summary>The reading under way; null until it begins, or where the pages were found read before.</summary>
    private PageReader? _reader;

    /// <summary>Where the reading is kept.</summary>
    private string _folder = "";

    public string Description => Str.Format("Conversion.Markdown.DescriptionFormat", Path.GetFileName(pages.Path));

    public async Task RunAsync(IJobRun run, CancellationToken stop)
    {
        try
        {
            _folder = readings.FolderOf(pages.Key, reading.ModelsVersion);
            var read = readings.Kept(_folder) ?? await ReadAsync(run, stop);
            if (read.Markdown.Trim().Length == 0) throw new InvalidOperationException(Str.Get("Conversion.Nothing"));
            await OpenAsync(read.Markdown);
        }
        finally
        {
            pages.Holding?.Dispose();
        }
    }

    private async Task<PagesRead> ReadAsync(IJobRun run, CancellationToken stop)
    {
        using var underWay = readings.Begin(_folder);
        run.Tell(Str.Get("Conversion.Preparing"));
        _reader = new PageReader(reading, pictures, ai, diagrams);
        try
        {
            var (read, drawings) = await _reader.ReadAsync(pages, PageReadings.FiguresOf(_folder), PageReadings.FiguresLink,
                                                           new Told(so => run.Tell(Detail(so))), run, stop);
            await readings.KeepAsync(_folder, read, drawings, stop);
            return read;
        }
        catch
        {
            PageReadings.Discard(_folder);
            throw;
        }
    }

    public void OpenSoFar()
    {
        if (_reader?.SoFar() is { } markdown && markdown.Trim().Length > 0) _ = OpenAsync(markdown);
    }

    /// <summary>What the job's row says of how far the reading has got.</summary>
    internal static string Detail(PagesSoFar so)
    {
        if (so.DrawingFigure is { } figure) return Str.Format("Conversion.Drawing", figure);
        string page = Str.Format("Conversion.Reading", so.Page, so.Pages);
        return TimeLeft(so.Reading, so.Page - 1, so.Pages) is { } left ? Str.Format("Conversion.Left", page, DurationFormatter.FormatEta(left)) : page;
    }

    /// <summary>
    /// How long the pages still to read should take at the pace of those read: <paramref name="reading"/> over the
    /// <paramref name="done"/> pages read, for each of the rest of <paramref name="pages"/>; null before a page is read, or once
    /// all are.
    /// </summary>
    public static TimeSpan? TimeLeft(TimeSpan reading, int done, int pages)
        => done <= 0 || done >= pages ? null : reading / done * (pages - done);

    /// <summary>
    /// <paramref name="markdown"/> as a draft of its own, opened in the Markdown editor in the right-hand pane beside the page that
    /// asked while it is open, else as a tab of its own; offered to be saved beside the pages' file, its crumbs leading back to it.
    /// </summary>
    private async Task OpenAsync(string markdown)
    {
        string draft = await Task.Run(() => Draft(markdown));
        OriginBreadcrumbs.Register(draft, pages.OriginKind, pages.OriginParams, Path.GetFileName(pages.Path));
        var parameters = new Dictionary<string, string> { ["path"] = draft, ["draft"] = Path.GetDirectoryName(pages.Path) ?? "" };
        await shell.RunOnUiAsync(() =>
        {
            if (caller is not null && shell.GetOpenTabs().Contains(caller)) shell.OpenTab("Markdown", parameters, caller, inRightPane: true);
            else shell.OpenTab("Markdown", parameters);
        });
    }

    /// <summary>
    /// The reading as a draft of its own (<see cref="DraftLocation"/>), named after the pages' file — <c>scan.md</c>, its figures in
    /// <c>scan.figures</c> beside it — holding only the figures its text shows or links to. In the app's drafts folder, not the temp
    /// folder: Windows' clean-up would take its figures while it is open.
    /// </summary>
    private string Draft(string markdown)
    {
        string name = Path.GetFileNameWithoutExtension(pages.Path);
        string draft = DraftLocation.NewFile(name + ".md", drafts);
        string folder = Path.GetDirectoryName(draft)!;
        string figures = name + ".figures";
        foreach (var figure in MarkdownAttachments.Paths(markdown))
        {
            string from = Path.Combine(_folder, figure);
            if (!File.Exists(from)) continue;
            string to = Path.Combine(folder, figures, Path.GetFileName(figure));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(from, to, overwrite: true);
        }
        File.WriteAllText(draft, markdown.Replace("](" + PageReadings.FiguresLink + "/", "](" + Uri.EscapeDataString(figures) + "/", StringComparison.Ordinal));
        return draft;
    }

    /// <summary>Each report as it is made, on the reading's own thread.</summary>
    private sealed class Told(Action<PagesSoFar> tell) : IProgress<PagesSoFar>
    {
        public void Report(PagesSoFar value) => tell(value);
    }
}
