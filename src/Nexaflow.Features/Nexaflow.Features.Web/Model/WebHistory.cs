using System.Text.Json;
using System.Text.Json.Serialization;

using Nexaflow.Features.Common;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Web.Model;

/// <summary>
/// The pages a workspace's Web tabs have been to, which the address bar offers back as it is typed in (<see cref="SuggestAsync"/>).
/// Kept on this machine alone, in the workspace's local folder (<see cref="IWorkspaceLocalData"/>), for <see cref="KeptFor"/> and no
/// more than <see cref="MostKept"/> pages, and recorded only while the workspace's <see cref="WebConfig.RecordHistory"/> is on. Web
/// pages are kept, and files on this PC opened in a Web tab, as a browser keeps both. A page
/// is one address however often it was visited: its title as last seen, when it was last visited and how often.
/// <para>
/// A visit or a new title is a line added to one file, so going to a page costs a short write rather than the whole history; the
/// file is read once, off the UI thread, the first time anything asks, and written afresh when its lines have come to outnumber its
/// pages or some have aged out. A page forgotten rewrites it and clearing deletes it, so neither leaves the address on the disk.
/// Writes run in order, off the UI thread; one that fails leaves the history as it was in memory, and the file as it stood.
/// </para>
/// </summary>
[FeatureService]
[LocalDiskOnly("the history file in the workspace's own local folder under %LOCALAPPDATA% - never a path a person opened from a location")]
public sealed class WebHistory
{
    /// <summary>How long a page is kept after it was last visited.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    /// <summary>The most pages kept; past it, those visited longest ago go.</summary>
    public const int MostKept = 5000;

    private const string FolderName = "Web";
    private const string FileName   = "history.jsonl";

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    private readonly IWorkspaceLocalData _local;
    private readonly WebConfig _config;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, WebVisit> _pages = new(StringComparer.Ordinal);
    private Task? _loading;
    private Task _writing = Task.CompletedTask;

    public WebHistory(IWorkspaceLocalData local, WebConfig config) : this(local, config, static () => DateTimeOffset.Now) { }

    internal WebHistory(IWorkspaceLocalData local, WebConfig config, Func<DateTimeOffset> clock)
    {
        _local  = local;
        _config = config;
        _clock  = clock;
    }

    private string FilePath => Path.Combine(_local.FolderFor(FolderName), FileName);

    /// <summary>The page at <paramref name="address"/>, titled <paramref name="title"/>, has been gone to. Web pages and files only,
    /// and only while the workspace records its history.</summary>
    public async Task RecordVisitAsync(Uri address, string title)
    {
        if (!_config.RecordHistory || !Keeps(address)) return;
        await LoadedAsync().ConfigureAwait(false);

        var at  = _clock();
        var key = address.AbsoluteUri;
        lock (_gate)
        {
            _pages[key] = _pages.TryGetValue(key, out var known)
                ? known with { Title = title.Length > 0 ? title : known.Title, LastVisited = at, Visits = known.Visits + 1 }
                : new WebVisit(address, title, at, 1);
            Append(new Line { Address = key, Title = title.Length > 0 ? title : null, At = at, Visits = 1 });

            if (_pages.Count > MostKept && Prune(at)) Rewrite();
        }
    }

    /// <summary>The page at <paramref name="address"/> has retitled itself — a title that arrives after the page has loaded.</summary>
    public async Task RetitleAsync(Uri address, string title)
    {
        if (!_config.RecordHistory || title.Length == 0 || !Keeps(address)) return;
        await LoadedAsync().ConfigureAwait(false);

        var key = address.AbsoluteUri;
        lock (_gate)
        {
            if (!_pages.TryGetValue(key, out var known) || known.Title == title) return;
            _pages[key] = known with { Title = title };
            Append(new Line { Address = key, Title = title });
        }
    }

    /// <summary>The pages that match <paramref name="typed"/>, best first, no more than <paramref name="count"/> (<see cref="Rank"/>).</summary>
    public async Task<IReadOnlyList<WebVisit>> SuggestAsync(string typed, int count)
    {
        await LoadedAsync().ConfigureAwait(false);
        WebVisit[] pages;
        lock (_gate) pages = [.. _pages.Values];
        return Rank(pages, typed, _clock(), count);
    }

    /// <summary>Takes the page at <paramref name="address"/> out of the history, the file written again without it.</summary>
    public async Task ForgetAsync(Uri address)
    {
        await LoadedAsync().ConfigureAwait(false);
        lock (_gate)
            if (_pages.Remove(address.AbsoluteUri)) Rewrite();
    }

    /// <summary>Empties the history, and deletes its file.</summary>
    public async Task ClearAsync()
    {
        await LoadedAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _pages.Clear();
            Enqueue(static path => File.Delete(path));
        }
    }

    /// <summary>Completes once every change asked for so far is on the disk.</summary>
    internal Task WhenWrittenAsync()
    {
        lock (_gate) return _writing;
    }

    /// <summary>
    /// <paramref name="pages"/> that match <paramref name="typed"/>, best first: those whose address starts with it — the page being
    /// typed out, its scheme and <c>www.</c> aside — then those holding every word of it in their address or title; within each,
    /// the most visited lately first (<see cref="Frecency"/>).
    /// </summary>
    internal static IReadOnlyList<WebVisit> Rank(IEnumerable<WebVisit> pages, string typed, DateTimeOffset now, int count)
    {
        var bare = Bare(typed.Trim());
        if (bare.Length == 0) return [];
        var words = typed.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return pages
            .Select(page => (Page: page, Tier: Tier(page, bare, words)))
            .Where(match => match.Tier >= 0)
            .OrderBy(match => match.Tier)
            .ThenByDescending(match => Frecency(match.Page, now))
            .ThenByDescending(match => match.Page.LastVisited)
            .Take(count)
            .Select(match => match.Page)
            .ToList();
    }

    /// <summary>0 when the page's address starts with what was typed, 1 when every word typed is in its address or title, -1 otherwise.</summary>
    private static int Tier(WebVisit page, string bare, string[] words)
    {
        var address = Bare(page.Address.AbsoluteUri);
        if (address.StartsWith(bare, StringComparison.Ordinal)) return 0;

        var title = page.Title.ToLowerInvariant();
        return words.All(word => address.Contains(word, StringComparison.Ordinal) || title.Contains(word, StringComparison.Ordinal)) ? 1 : -1;
    }

    /// <summary>An address as it is typed: lower case, with no scheme and no <c>www.</c>.</summary>
    private static string Bare(string address)
    {
        var bare = address.ToLowerInvariant();
        if (bare.StartsWith("https://", StringComparison.Ordinal)) bare = bare[8..];
        else if (bare.StartsWith("http://", StringComparison.Ordinal)) bare = bare[7..];
        return bare.StartsWith("www.", StringComparison.Ordinal) ? bare[4..] : bare;
    }

    /// <summary>How often a page was visited, weighed by how lately: a visit this week counts for more than one two months ago.</summary>
    private static double Frecency(WebVisit page, DateTimeOffset now)
    {
        var age = now - page.LastVisited;
        var weight = age <= TimeSpan.FromDays(4)  ? 100
                   : age <= TimeSpan.FromDays(14) ? 70
                   : age <= TimeSpan.FromDays(31) ? 50
                   : 30;
        return page.Visits * weight;
    }

    /// <summary>A web page, or a file on this PC opened in a Web tab — as a browser keeps both; never <c>about:blank</c> and its kind.</summary>
    private static bool Keeps(Uri address) => address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps || address.IsFile;

    private Task LoadedAsync()
    {
        lock (_gate) return _loading ??= Task.Run(Load);
    }

    /// <summary>Reads the file, line by line, into the pages: a line that cannot be read — the last one of a write cut short — is passed over.</summary>
    private void Load()
    {
        List<Line> lines = [];
        try
        {
            var path = FilePath;
            if (File.Exists(path))
                foreach (var text in File.ReadLines(path))
                    if (Read(text) is { } line) lines.Add(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A history that cannot be read starts empty; the file is left for the next launch to try again.
            return;
        }

        lock (_gate)
        {
            foreach (var line in lines) Fold(line);
            var aged = Prune(_clock());
            if (aged || lines.Count > _pages.Count * 2 + 64) Rewrite();
        }
    }

    private static Line? Read(string text)
    {
        try { return JsonSerializer.Deserialize<Line>(text, Json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Takes one line into the pages: visits add to a page's count, a title replaces the one it had.</summary>
    private void Fold(Line line)
    {
        if (line.Address is not { } key || !Uri.TryCreate(key, UriKind.Absolute, out var address)) return;

        if (!_pages.TryGetValue(key, out var known))
        {
            if (line.Visits > 0) _pages[key] = new WebVisit(address, line.Title ?? string.Empty, line.At ?? default, line.Visits);
            return;
        }

        _pages[key] = known with
        {
            Title       = line.Title ?? known.Title,
            LastVisited = line.Visits > 0 && line.At is { } at && at > known.LastVisited ? at : known.LastVisited,
            Visits      = known.Visits + Math.Max(0, line.Visits),
        };
    }

    /// <summary>Drops the pages last visited longer ago than <see cref="KeptFor"/>, then the oldest past <see cref="MostKept"/>; true when any went.</summary>
    private bool Prune(DateTimeOffset now)
    {
        var before = _pages.Count;
        foreach (var key in _pages.Where(page => now - page.Value.LastVisited > KeptFor).Select(page => page.Key).ToList())
            _pages.Remove(key);

        if (_pages.Count > MostKept)
            foreach (var key in _pages.OrderBy(page => page.Value.LastVisited).Take(_pages.Count - MostKept).Select(page => page.Key).ToList())
                _pages.Remove(key);

        return _pages.Count != before;
    }

    private void Append(Line line)
    {
        var text = JsonSerializer.Serialize(line, Json) + "\n";
        Enqueue(path => File.AppendAllText(path, text));
    }

    /// <summary>Writes the file afresh, a line a page, through a copy beside it, so a write cut short leaves the last one whole.</summary>
    private void Rewrite()
    {
        var lines = _pages.Values
            .Select(page => JsonSerializer.Serialize(new Line
            {
                Address = page.Address.AbsoluteUri,
                Title   = page.Title.Length > 0 ? page.Title : null,
                At      = page.LastVisited,
                Visits  = page.Visits,
            }, Json))
            .ToList();

        Enqueue(path =>
        {
            var fresh = path + ".new";
            File.WriteAllLines(fresh, lines);
            File.Move(fresh, path, overwrite: true);
        });
    }

    /// <summary>Queues <paramref name="write"/> behind the writes before it, off the UI thread. Called under the gate.</summary>
    private void Enqueue(Action<string> write)
    {
        var path = FilePath;
        _writing = _writing.ContinueWith(_ =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                write(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The history in memory stands; the file is as the last write that worked left it.
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>One line of the file: a page, the visits it adds and when the last was, and its title when it has one.</summary>
    private sealed class Line
    {
        [JsonPropertyName("u")]  public string? Address { get; init; }
        [JsonPropertyName("t")]  public string? Title { get; init; }
        [JsonPropertyName("at")] public DateTimeOffset? At { get; init; }
        [JsonPropertyName("n")]  public int Visits { get; init; }
    }
}
