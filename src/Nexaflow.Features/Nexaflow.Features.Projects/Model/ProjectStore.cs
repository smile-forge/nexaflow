using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project as its folder keeps it: a <c>.nf</c> folder holding <c>project.json</c> (its name, description and completion
/// criteria), a markdown file under <c>items</c> for each backlog item, named by the item's id, and <c>activity.jsonl</c>, its
/// history. A change writes only the file of what changed, so a person and an assistant working on different items never write
/// over each other, and each file takes the old one's place whole. What a file holds that is not known here stays in it.
/// </summary>
[LocalDiskOnly("the .nf folder of a project under the projects folder chosen in the Projects settings")]
public static class ProjectStore
{
    /// <summary>The folder, inside the project's own, that holds everything Nexaflow keeps about it.</summary>
    public const string FolderName = ".nf";

    /// <summary>The single file earlier versions kept a project in.</summary>
    public const string SingleFileName = ".project";

    private const string HeaderFileName  = "project.json";
    private const string ItemsFolderName = "items";
    private const string HistoryFileName = "activity.jsonl";
    private const string ItemExtension   = ".md";

    /// <summary>How far apart two neighbouring items' ranks start, so one can be moved between them without writing either.</summary>
    public const long RankStep = 1024;

    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented               = true,
        PropertyNameCaseInsensitive = true,
        Encoder                     = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters                  = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static string FolderOf(string projectDir)      => Path.Combine(projectDir, FolderName);
    public static string ItemsFolderOf(string projectDir) => Path.Combine(projectDir, FolderName, ItemsFolderName);
    public static string MemoryFolderOf(string projectDir) => Path.Combine(projectDir, FolderName, "memory");
    public static string PlansFolderOf(string projectDir) => Path.Combine(projectDir, FolderName, "plans");
    public static string TasksFolderOf(string projectDir) => Path.Combine(projectDir, FolderName, "tasks");
    public static string RunsFolderOf(string projectDir) => Path.Combine(projectDir, FolderName, "runs");

    /// <summary>The folders of the store there are now, each to be followed on its own: a project has none until it is first written,
    /// and no memory until something is remembered.</summary>
    public static IReadOnlyList<string> FoldersOf(string projectDir) =>
        [.. new[] { FolderOf(projectDir), ItemsFolderOf(projectDir), MemoryFolderOf(projectDir), PlansFolderOf(projectDir), TasksFolderOf(projectDir), RunsFolderOf(projectDir) }.Where(Directory.Exists)];
    public static string HeaderPath(string projectDir)    => Path.Combine(projectDir, FolderName, HeaderFileName);
    public static string HistoryPath(string projectDir)   => Path.Combine(projectDir, FolderName, HistoryFileName);
    public static string ItemPath(string projectDir, Guid id) => Path.Combine(ItemsFolderOf(projectDir), id.ToString("D") + ItemExtension);

    /// <summary>Whether the folder's project is kept this way: false for one never written, or still in its single file.</summary>
    public static bool Exists(string projectDir) => Directory.Exists(FolderOf(projectDir));

    // ── Reading ──

    /// <summary>The whole project, its backlog in order.</summary>
    /// <exception cref="ProjectFileException">One of its files cannot be read.</exception>
    public static ProjectInfo Read(string projectDir, string fallbackName)
    {
        var info = ReadHeader(projectDir, fallbackName);
        info.Backlog = ReadItems(projectDir);
        return info;
    }

    /// <summary>The project without its backlog: what a list of projects needs.</summary>
    /// <exception cref="ProjectFileException">The file cannot be read.</exception>
    public static ProjectInfo ReadHeader(string projectDir, string fallbackName)
    {
        var path = HeaderPath(projectDir);
        var info = Reading(path, text => JsonSerializer.Deserialize<ProjectInfo>(text, _json)
                                         ?? throw new InvalidDataException("it does not hold a project."))
                   ?? new ProjectInfo { Name = fallbackName };
        info.CompletionCriteria ??= [];   // a list written as null holds nothing, as do null entries in one
        info.CompletionCriteria.RemoveAll(criterion => criterion is null);
        info.Backlog = [];

        // Every change adds to the history, whichever file it wrote.
        var history = HistoryPath(projectDir);
        if (File.Exists(history) && File.GetLastWriteTimeUtc(history) is var changed && !(info.LastUpdate > changed)) info.LastUpdate = changed;
        return info;
    }

    /// <summary>How many items the backlog holds, without reading one.</summary>
    public static int CountItems(string projectDir) => ItemIds(projectDir).Count();

    /// <summary>Every item, in the order they are worked through.</summary>
    /// <exception cref="ProjectFileException">An item's file cannot be read.</exception>
    public static List<BacklogItem> ReadItems(string projectDir) =>
    [
        .. ItemIds(projectDir).Select(id => ReadItem(projectDir, id)).OfType<BacklogItem>()   // one deleted since it was listed is gone
                              .OrderBy(item => item.Rank).ThenBy(item => item.Created).ThenBy(item => item.Id),
    ];

    /// <summary>One item, or null when the project has none with that id.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be read.</exception>
    public static BacklogItem? ReadItem(string projectDir, Guid id) => Reading(ItemPath(projectDir, id), text =>
    {
        var file = HeadedMarkdown.Parse(text);
        return new BacklogItem
        {
            Id          = id,
            Title       = file["title"] ?? string.Empty,
            Description = file.Body,
            StatusKey   = file["status"] ?? string.Empty,
            Rank        = long.TryParse(file["rank"], CultureInfo.InvariantCulture, out var rank) ? rank : long.MaxValue,
            Assignee    = AssigneeNamed(file["assignee"]),
            WaitingOn   = file["waiting on"] ?? string.Empty,
            Plan        = Guid.TryParse(file["plan"], out var plan) ? plan : null,
            Created     = Time(file["created"]),
            Changed     = Time(file["changed"]),
            Closed      = Time(file["closed"]),
        };
    });

    /// <summary>The items' ids, from their files' names. A file named anything else is not an item: a person's own note, left alone.</summary>
    private static IEnumerable<Guid> ItemIds(string projectDir)
    {
        var folder = ItemsFolderOf(projectDir);
        if (!Directory.Exists(folder)) yield break;
        foreach (var path in Directory.EnumerateFiles(folder, "*" + ItemExtension))
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id)) yield return id;
    }

    // ── Writing ──

    /// <summary>Writes the project's name, description and criteria. Its backlog is not in that file and is not touched.</summary>
    /// <exception cref="ProjectFileException">The file cannot be written.</exception>
    public static void WriteHeader(string projectDir, ProjectInfo info)
        => Replace(HeaderPath(projectDir), HeaderText(info));

    /// <summary>Writes one item, keeping what its file holds that is not known here.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be read, or cannot be written.</exception>
    public static void WriteItem(string projectDir, BacklogItem item)
    {
        var path = ItemPath(projectDir, item.Id);
        Replace(path, ItemText(item, Reading(path, HeadedMarkdown.Parse) ?? new HeadedMarkdown()));
    }

    /// <summary>Takes one item out of the backlog.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be deleted.</exception>
    public static void DeleteItem(string projectDir, Guid id)
    {
        Delete(ItemPath(projectDir, id));
    }

    /// <summary>Deletes one of the store's files; nothing to do when its folder was never made.</summary>
    internal static void Delete(string path) => Guarded(path, () => { if (File.Exists(path)) File.Delete(path); });

    /// <summary>
    /// Makes the folder's store, holding <paramref name="info"/> and its backlog in the order given. It is made whole beside its
    /// place and then put there, so a store cut short never stands for the project. The single file of an earlier version, when
    /// there is one, is kept inside it. Git is told to pass the folder over; taking its <c>.gitignore</c> out changes that for good.
    /// </summary>
    /// <exception cref="ProjectFileException">It cannot be written; the folder is as it was.</exception>
    public static void Create(string projectDir, ProjectInfo info, ProjectActivityEntry? first = null)
    {
        var place  = FolderOf(projectDir);
        var single = Path.Combine(projectDir, SingleFileName);
        var made   = $"{place}.{Guid.NewGuid():N}.tmp";

        Guarded(place, () =>
        {
            try
            {
                var items = Directory.CreateDirectory(Path.Combine(made, ItemsFolderName)).FullName;
                File.WriteAllText(Path.Combine(made, ".gitignore"), "*\n");
                File.WriteAllText(Path.Combine(made, HeaderFileName), HeaderText(info));

                var rank = 0L;
                foreach (var item in info.Backlog)
                {
                    item.Rank = rank += RankStep;
                    File.WriteAllText(Path.Combine(items, item.Id.ToString("D") + ItemExtension), ItemText(item, new HeadedMarkdown()));
                }

                if (first is not null) ProjectHistory.Append(Path.Combine(made, HistoryFileName), first);
                if (File.Exists(single)) File.Copy(single, Path.Combine(made, SingleFileName));

                File.SetAttributes(made, File.GetAttributes(made) | FileAttributes.Hidden);
                Directory.Move(made, place);
            }
            finally
            {
                if (Directory.Exists(made)) Directory.Delete(made, recursive: true);
            }
        });

        // The store now stands for the project, with a copy of the file inside; one that cannot be deleted is only in the way.
        try { File.Delete(single); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ── The files' text ──

    private static string HeaderText(ProjectInfo info)
    {
        if (info.Id == Guid.Empty) info.Id = Guid.NewGuid();
        info.SchemaVersion = Math.Max(info.SchemaVersion, ProjectInfo.CurrentSchemaVersion);   // a newer version's file stays its own

        var written = JsonSerializer.SerializeToNode(info, _json)!.AsObject();
        written.Remove(nameof(ProjectInfo.Backlog));   // each item has a file of its own
        return written.ToJsonString(_json);
    }

    private static string ItemText(BacklogItem item, HeadedMarkdown file)
    {
        file["title"]  = item.Title;
        file["status"] = item.StatusKey;
        file["rank"]   = item.Rank.ToString(CultureInfo.InvariantCulture);
        if (item.Assignee != AssigneeNamed(file["assignee"])) file["assignee"] = WordOf(item.Assignee);
        file["waiting on"] = item.WaitingOn.Length == 0 ? null : item.WaitingOn;
        file["plan"]       = item.Plan?.ToString("D");
        if (item.Created != Time(file["created"])) file["created"] = Text(item.Created);
        if (item.Changed != Time(file["changed"])) file["changed"] = Text(item.Changed);
        if (item.Closed  != Time(file["closed"]))  file["closed"]  = Text(item.Closed);
        file.Body = item.Description;
        return file.ToString();
    }

    /// <summary>Who <paramref name="word"/> names, as an item's file and its history write it; nobody for any other word.</summary>
    public static BacklogAssignee AssigneeNamed(string? word) => word?.ToLowerInvariant() switch
    {
        "me"    => BacklogAssignee.Me,
        "agent" => BacklogAssignee.Agent,
        _       => BacklogAssignee.Nobody,
    };

    /// <summary>The word an item's file and its history write for <paramref name="assignee"/>, null for nobody.</summary>
    public static string? WordOf(BacklogAssignee assignee) => assignee switch
    {
        BacklogAssignee.Me    => "me",
        BacklogAssignee.Agent => "agent",
        _                     => null,
    };

    internal static DateTime? Time(string? written) =>
        DateTime.TryParse(written, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : null;

    internal static string? Text(DateTime? time) => time?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    // ── The disk ──

    /// <summary>What <paramref name="read"/> makes of the file's text, or null when there is no file.</summary>
    internal static T? Reading<T>(string path, Func<string, T> read) where T : class => Guarded(path, () =>
    {
        try
        {
            // Shared for deletion too, so a save taking the file's place is never refused because it is being read.
            using var file   = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            return read(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    });

    /// <summary>Writes the text beside the file and puts it in the file's place whole: a write cut short leaves the old file.</summary>
    internal static void Replace(string path, string text) => Guarded(path, () =>
    {
        var written = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(written, text);
            if (File.Exists(path)) File.Replace(written, path, destinationBackupFileName: null);
            else File.Move(written, path);
        }
        finally
        {
            File.Delete(written);   // nothing to delete once it has taken the file's place
        }
    });

    private static void Guarded(string path, Action act) => Guarded<object?>(path, () => { act(); return null; });

    /// <summary>Runs <paramref name="act"/>, saying which file it was when the file or the disk refuses.</summary>
    private static T Guarded<T>(string path, Func<T> act)
    {
        try { return act(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            throw new ProjectFileException(path, $"{Path.GetFileName(path)}: {ex.Message}", ex);
        }
    }
}
