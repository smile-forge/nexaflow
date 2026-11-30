using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Conversion.Pages;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Conversion;

/// <summary>
/// The readings of pictured pages kept in the app's cache, a folder each, named by what was read and the models that read it —
/// the oldest let go past a budget — so the same pages are found read again at once, and what a conversion read is the
/// assistant's too, with what became of each figure shown to the image model kept beside it, to be looked into. One reading of
/// the same pages at a time: another is refused while it is under way, and finds it once it is kept.
/// </summary>
[FeatureService]
[LocalDiskOnly(Here)]
public sealed class PageReadings
{
    /// <summary>Why a reading's files are on the disk directly: they are this machine's own, in the app's cache — never the file the pages came from.</summary>
    internal const string Here = "readings kept in the app's cache";

    /// <summary>What a reading's figures folder is called beside its Markdown, and how its links name it.</summary>
    public const string FiguresLink = "page.figures";

    private const string KeptMarkdown = "page.md";

    /// <summary>What each page's own text is kept in beside the reading's Markdown.</summary>
    private const string PagesFile = "pages.json";

    /// <summary>What became of each figure shown to the image model, kept beside the reading so why one stays a picture can be looked into.</summary>
    private const string DrawingsFile = "figures.json";

    /// <summary>The most every kept reading together is let come to, in bytes, before those used longest ago are let go.</summary>
    private const long Budget = 4L << 30;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The folder each reading is kept in a folder of its own under.</summary>
    private readonly string _readings;

    private readonly HashSet<string> _underWay = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Readings kept in the app's cache.</summary>
    public PageReadings() : this(CacheLocation.Folder("page-readings")) { }

    /// <param name="readings">Where readings are kept.</param>
    internal PageReadings(string readings) => _readings = readings;

    /// <summary>Where the reading of the pages named <paramref name="key"/> by models of <paramref name="modelsVersion"/> is kept.</summary>
    public string FolderOf(string key, string modelsVersion)
        => Path.Combine(_readings, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key + "\n" + modelsVersion)))[..16]);

    /// <summary>Where a reading in <paramref name="folder"/> cuts its figures, linked as <see cref="FiguresLink"/>.</summary>
    public static string FiguresOf(string folder) => Path.Combine(folder, FiguresLink);

    /// <summary>The reading kept in <paramref name="folder"/>, found again — or null where none is.</summary>
    public PagesRead? Kept(string folder)
    {
        string markdown = Path.Combine(folder, KeptMarkdown);
        if (!File.Exists(markdown)) return null;
        CacheLocation.Touch(folder);
        string pages = Path.Combine(folder, PagesFile);
        return new PagesRead(File.ReadAllText(markdown),
                             File.Exists(pages) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(pages)) ?? [] : []);
    }

    /// <summary>
    /// Begins a reading into <paramref name="folder"/>, emptied for it; disposing the handle ends it. A reading of the same pages
    /// under way already is refused.
    /// </summary>
    /// <exception cref="InvalidOperationException">The same pages are being read now.</exception>
    public IDisposable Begin(string folder)
    {
        lock (_underWay)
            if (!_underWay.Add(folder)) throw new InvalidOperationException(Str.Get("Conversion.Busy"));
        Discard(folder);
        Directory.CreateDirectory(folder);
        return new UnderWay(this, folder);
    }

    /// <summary>Keeps <paramref name="read"/> in <paramref name="folder"/>, its figures already there, and lets go of the readings used longest ago past the budget.</summary>
    public async Task KeepAsync(string folder, PagesRead read, IReadOnlyList<FigureDrawing> drawings, CancellationToken ct)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, PagesFile), JsonSerializer.Serialize(read.Pages), ct);
        if (drawings.Count > 0)
            await File.WriteAllTextAsync(Path.Combine(folder, DrawingsFile), JsonSerializer.Serialize(drawings, Indented), ct);
        // The Markdown last: it is what says the reading is whole.
        await File.WriteAllTextAsync(Path.Combine(folder, KeptMarkdown), read.Markdown, ct);
        CacheLocation.Bound(_readings, Budget, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(folder) });
    }

    /// <summary>Lets go of what a reading left in <paramref name="folder"/>: one stopped, deleted or failed part-way.</summary>
    public static void Discard(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private sealed class UnderWay(PageReadings readings, string folder) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return;
            lock (readings._underWay) readings._underWay.Remove(folder);
        }
    }
}
