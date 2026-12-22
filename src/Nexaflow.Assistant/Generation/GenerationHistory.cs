using System.IO;
using System.Text.Json;
using Nexaflow.Providers.Common;

namespace Nexaflow.Assistant.Generation;

/// <summary>
/// A workspace's generation history (<see cref="IGenerationHistory"/>), kept in its folder: <c>index.jsonl</c>, one entry a line,
/// oldest first, the record held as the same properties its XMP carries so what a later version adds survives; and
/// <c>thumbs/&lt;id&gt;.webp</c>, a thumbnail of each, so an entry still shows after its picture moves or goes. Read on first use.
/// Past <see cref="GenerationHistoryConfig.Pictures"/> the oldest unpinned entries go; while <see cref="GenerationHistoryConfig.Keep"/>
/// is off nothing is recorded. Safe to use from any thread.
/// </summary>
/// <param name="folder">The workspace's history folder, asked at each use so a rename is followed.</param>
/// <param name="settings">Whether a history is kept, and how much of it.</param>
/// <param name="thumbnails">Shrinks a picture to its thumbnail.</param>
public sealed class GenerationHistory(Func<string> folder, GenerationHistoryConfig settings, IPictureFitting thumbnails) : IGenerationHistory
{
    /// <summary>The longest side of a thumbnail, in pixels.</summary>
    internal const int ThumbnailSide = 256;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Lock _lock = new();

    /// <summary>Oldest first; null until first read.</summary>
    private List<GenerationEntry>? _entries;

    /// <summary>The index <see cref="_entries"/> were read from: read again once the folder is another, where their thumbnails now are.</summary>
    private string? _readFrom;

    private string Index => Path.Combine(folder(), "index.jsonl");

    private string Thumbs => Path.Combine(folder(), "thumbs");

    public bool IsRecording => settings.Keep;

    public event Action? Changed;

    /// <summary>
    /// Adds the picture saved at <paramref name="path"/>, made as <paramref name="made"/> says, with a thumbnail of
    /// <paramref name="picture"/>; null where the history is not kept.
    /// </summary>
    internal GenerationEntry? Record(MadeWith made, string path, bool kept, MediaBytes picture)
    {
        if (!settings.Keep) return null;
        var id = Guid.NewGuid().ToString("N");
        var entry = new GenerationEntry(id, made, path, kept, Pinned: false, ThumbnailOf(id, picture));
        List<GenerationEntry> dropped;
        lock (_lock)
        {
            var entries = Entries();
            entries.Add(entry);
            dropped = Trimmed(entries);
            if (dropped.Count == 0) AppendLine(entry);
            else Rewrite(entries);
        }
        foreach (var gone in dropped) DeleteThumbnail(gone);
        Changed?.Invoke();
        return entry;
    }

    public IReadOnlyList<GenerationEntry> Query(GenerationQuery query)
    {
        IEnumerable<GenerationEntry> admitted;
        lock (_lock) admitted = [.. Entries()];
        admitted = admitted.Reverse();
        if (query.Text is { Length: > 0 } text) admitted = admitted.Where(e => e.Made.Prompt.Contains(text, StringComparison.OrdinalIgnoreCase));
        if (query.Model is { Length: > 0 } model)
            admitted = admitted.Where(e => string.Equals(e.Made.Model.Name, model, StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(e.Made.Model.Id, model, StringComparison.OrdinalIgnoreCase));
        if (query.Kind is { } kind) admitted = admitted.Where(e => e.Made.Kind == kind);
        if (query.Since is { } since) admitted = admitted.Where(e => e.Made.Made >= since);
        if (query.Limit is { } limit) admitted = admitted.Take(Math.Max(0, limit));
        return [.. admitted];
    }

    public GenerationEntry? Find(string path)
    {
        lock (_lock) return Entries().LastOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    public void Kept(string path, string? savedAt = null)
        => Change(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase), e => e with { Kept = true, Path = savedAt ?? e.Path });

    public void Pin(string id, bool pinned) => Change(e => e.Id == id, e => e with { Pinned = pinned });

    public void Forget(string id)
    {
        GenerationEntry? gone;
        lock (_lock)
        {
            var entries = Entries();
            gone = entries.FirstOrDefault(e => e.Id == id);
            if (gone is null) return;
            entries.Remove(gone);
            Rewrite(entries);
        }
        DeleteThumbnail(gone);
        Changed?.Invoke();
    }

    public void Clear()
    {
        List<GenerationEntry> gone;
        lock (_lock)
        {
            var entries = Entries();
            if (entries.Count == 0) return;
            gone = [.. entries];
            entries.Clear();
            Rewrite(entries);
        }
        foreach (var entry in gone) DeleteThumbnail(entry);
        Changed?.Invoke();
    }

    /// <summary>The entries <paramref name="matches"/> admits, changed as <paramref name="change"/> says and written.</summary>
    private void Change(Func<GenerationEntry, bool> matches, Func<GenerationEntry, GenerationEntry> change)
    {
        lock (_lock)
        {
            var entries = Entries();
            bool changed = false;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!matches(entries[i])) continue;
                entries[i] = change(entries[i]);
                changed = true;
            }
            if (!changed) return;
            Rewrite(entries);
        }
        Changed?.Invoke();
    }

    /// <summary>The oldest unpinned entries past what the settings keep, taken out of <paramref name="entries"/>.</summary>
    private List<GenerationEntry> Trimmed(List<GenerationEntry> entries)
    {
        int over = entries.Count - Math.Max(0, settings.Pictures);
        var dropped = new List<GenerationEntry>();
        for (int i = 0; i < entries.Count && dropped.Count < over; i++)
            if (!entries[i].Pinned) dropped.Add(entries[i]);
        foreach (var gone in dropped) entries.Remove(gone);
        return dropped;
    }

    private List<GenerationEntry> Entries()
    {
        var index = Index;
        if (_entries is not null && _readFrom == index) return _entries;
        _readFrom = index;
        _entries  = [];
        if (!File.Exists(index)) return _entries;
        foreach (var line in File.ReadLines(index))
            if (Read(line) is { } entry) _entries.Add(entry);
        return _entries;
    }

    /// <summary>The entry <paramref name="line"/> holds; null where it does not read as one.</summary>
    private GenerationEntry? Read(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            if (JsonSerializer.Deserialize<IndexLine>(line, Json) is not { } read) return null;
            var properties = read.Made.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.Ordinal);
            if (MadeWith.FromProperties(properties) is not { } made) return null;
            var thumbnail = read.Thumbnail is { Length: > 0 } name ? Path.Combine(Thumbs, name) : null;
            return new GenerationEntry(read.Id, made, read.Path, read.Kept, read.Pinned, thumbnail);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Written(GenerationEntry entry) => JsonSerializer.Serialize(new IndexLine(
        entry.Id, entry.Path, entry.Kept, entry.Pinned, entry.Thumbnail is { } thumbnail ? Path.GetFileName(thumbnail) : null,
        entry.Made.Properties().ToDictionary(p => p.Key, p => p.Value.ToList(), StringComparer.Ordinal)), Json);

    private void AppendLine(GenerationEntry entry)
    {
        Directory.CreateDirectory(folder());
        File.AppendAllText(Index, Written(entry) + "\n");
    }

    /// <summary>The index written afresh, whole, so a reader never sees half of it.</summary>
    private void Rewrite(List<GenerationEntry> entries)
    {
        Directory.CreateDirectory(folder());
        var fresh = Index + ".new";
        File.WriteAllLines(fresh, entries.Select(Written));
        File.Move(fresh, Index, overwrite: true);
    }

    /// <summary>The thumbnail of <paramref name="picture"/> written for entry <paramref name="id"/>; null where it cannot be made.</summary>
    private string? ThumbnailOf(string id, MediaBytes picture)
    {
        try
        {
            var shrunk = thumbnails.ShrunkToWebp(picture, ThumbnailSide);
            Directory.CreateDirectory(Thumbs);
            var path = Path.Combine(Thumbs, id + ".webp");
            File.WriteAllBytes(path, shrunk.Bytes);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private static void DeleteThumbnail(GenerationEntry entry)
    {
        if (entry.Thumbnail is not { } thumbnail) return;
        try { File.Delete(thumbnail); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a thumbnail left behind is only space */ }
    }

    /// <summary>One line of the index.</summary>
    private sealed record IndexLine(string Id, string Path, bool Kept, bool Pinned, string? Thumbnail, Dictionary<string, List<string>> Made);
}
