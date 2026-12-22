using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// Core local implementation of all project operations. Shared by the ToolManager (local mode) and the
/// MCP server. Per-project methods take a folder name relative to <see cref="RootPath"/>; the UI supplies
/// a <c>rootOverride</c> so the same code drives projects in any bucket (active / shelf / archive).
/// </summary>
[LocalDiskOnly("the projects folder chosen in the Projects settings, on this disk, which the Projects MCP server shares")]
public class ProjectOperations : IProjectTools
{
    private readonly ProjectsConfig _config;
    private readonly string? _rootOverride;

    // Reads dynamically so config changes are picked up without recreation.
    private string _rootPath => _rootOverride ?? _config.ProjectDirectory;

    /// <summary>The root directory under which this instance's project folders live.</summary>
    public string RootPath => _rootPath;

    private static readonly JsonSerializerOptions _jsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private static readonly JsonSerializerOptions _jsonWriteOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly TransactionalFileService _txService;

    /// <param name="config">Shared per-workspace config (project roots + backlog status defs).</param>
    /// <param name="rootOverride">When set, per-project methods resolve under this root instead of
    /// <see cref="ProjectsConfig.ProjectDirectory"/> — used to open shelf/archive projects.</param>
    /// <param name="clock">What dates a change; the system's when null.</param>
    public ProjectOperations(ProjectsConfig config, string? rootOverride = null, TransactionalFileService? txService = null, TimeProvider? clock = null)
    {
        _config       = config;
        _rootOverride = rootOverride;
        _txService    = txService ?? new TransactionalFileService();
        _clock        = clock ?? TimeProvider.System;
    }

    private readonly TimeProvider _clock;

    /// <summary>The time a change made now is dated, in UTC.</summary>
    public DateTime Now => _clock.GetUtcNow().UtcDateTime;

    /// <summary>Who the changes made now are recorded as made by.</summary>
    public ProjectActor Actor { get; private set; } = ProjectActor.Person;

    /// <summary>Runs <paramref name="work"/> with its changes recorded as <paramref name="actor"/>'s.</summary>
    public T ActingAs<T>(ProjectActor actor, Func<T> work)
    {
        var before = Actor;
        Actor = actor;
        try { return work(); }
        finally { Actor = before; }
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    /// <summary>The project's folder, which must be there.</summary>
    private string ProjectDirectory(string folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
            throw new ArgumentException("Project folder name must not be empty.", nameof(folderName));

        var projectDir = Path.Combine(_rootPath, folderName);
        return Directory.Exists(projectDir)
            ? projectDir
            : throw new ArgumentException($"Project folder '{folderName}' does not exist.", nameof(folderName));
    }

    private ProjectInfo LoadProject(string folderName) => LoadProjectFile(ProjectDirectory(folderName), folderName);

    /// <summary>
    /// Read-only load of the project in an absolute folder path: from its <c>.nf</c> folder, or from the single <c>.project</c> file
    /// of an earlier version, which is mapped forward in memory (see <see cref="ProjectMigration"/>) WITHOUT writing, so browsing an
    /// old project is safe; only <see cref="UpgradeSchema"/> persists it. A folder with neither, or an empty file, is a project with
    /// nothing in it yet.
    /// </summary>
    /// <exception cref="ProjectFileException">A file holds something that cannot be read, or cannot be opened.</exception>
    public static ProjectInfo LoadProjectFile(string projectDir, string? fallbackName = null)
    {
        var name = fallbackName ?? Path.GetFileName(projectDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (ProjectStore.Exists(projectDir)) return ProjectStore.Read(projectDir, name);

        var filePath = Path.Combine(projectDir, ProjectStore.SingleFileName);
        if (!File.Exists(filePath)) return new ProjectInfo { Name = name };

        try
        {
            var json = File.ReadAllText(filePath);
            return string.IsNullOrWhiteSpace(json) ? new ProjectInfo { Name = name } : Parse(json, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
                                      or ArgumentException)   // a name written twice in one object
        {
            throw new ProjectFileException(filePath, $"{ProjectStore.SingleFileName}: {ex.Message}", ex);
        }
    }

    private static ProjectInfo Parse(string json, string fallbackName)
    {
        if (JsonNode.Parse(json) is not JsonObject node) throw new InvalidDataException("it does not hold a project.");
        if (SchemaVersionOf(node) < 2) return ProjectMigration.FromLegacy(node, fallbackName);

        var info = JsonSerializer.Deserialize<ProjectInfo>(json, _jsonReadOptions)
                   ?? throw new InvalidDataException("it does not hold a project.");
        info.CompletionCriteria ??= [];   // a list written as null holds nothing, as do null entries in one
        info.Backlog            ??= [];
        info.CompletionCriteria.RemoveAll(criterion => criterion is null);
        info.Backlog.RemoveAll(item => item is null);
        info.SchemaVersion = ProjectInfo.SingleFileSchemaVersion;
        return info;
    }

    /// <summary>The file's schema version — 1 when it names none, as files from before there were versions do.</summary>
    private static int SchemaVersionOf(JsonObject node)
    {
        foreach (var kv in node)
            if (string.Equals(kv.Key, "schemaVersion", StringComparison.OrdinalIgnoreCase) && kv.Value is { } written)
                return written is JsonValue value && value.TryGetValue(out int version)
                    ? version
                    : throw new InvalidDataException("its schema version is not a whole number.");
        return 1;
    }

    /// <summary>
    /// The folder of a project about to be changed, its store made if this is the first thing ever written to it. Its header is
    /// read first, which fails for one that cannot be read, so nothing is written to a damaged project. One still in the single
    /// file of an earlier version is refused: it is upgraded when the person says so, never by a change.
    /// </summary>
    internal string WritableProject(string folderName)
    {
        var projectDir = ProjectDirectory(folderName);
        if (ProjectStore.Exists(projectDir))
        {
            ProjectStore.ReadHeader(projectDir, folderName);
            return projectDir;
        }

        var info = LoadProjectFile(projectDir, folderName);
        if (info.SchemaVersion < ProjectInfo.CurrentSchemaVersion)
            throw new InvalidOperationException($"Project '{folderName}' is in an older format and must be upgraded before it can be changed.");
        ProjectStore.Create(projectDir, info);
        return projectDir;
    }

    /// <summary>Changes the project's own fields by <paramref name="change"/>, which says whether there was anything to change.</summary>
    private void ChangeHeader(string folderName, ProjectChangeKind kind, Func<ProjectInfo, bool> change)
    {
        var projectDir = WritableProject(folderName);
        var info       = ProjectStore.ReadHeader(projectDir, folderName);
        if (!change(info)) return;

        info.LastUpdate = Now;
        ProjectStore.WriteHeader(projectDir, info);
        Record(projectDir, new ProjectActivityEntry(Now, Actor, kind));
    }

    /// <summary>Changes one backlog item by <paramref name="change"/>, which gives each thing it changed for the history: none when
    /// the item already was as asked, and nothing is written.</summary>
    private BacklogItem ChangeItem(string folderName, Guid id, Func<BacklogItem, IReadOnlyList<ProjectActivityEntry>> change)
    {
        var projectDir = WritableProject(folderName);
        var item       = ProjectStore.ReadItem(projectDir, id) ?? throw new ArgumentException($"Backlog item {id} not found.");
        var changes    = change(item);
        if (changes.Count == 0) return item;

        item.Changed = Now;
        ProjectStore.WriteItem(projectDir, item);
        foreach (var entry in changes) Record(projectDir, entry);
        return item;
    }

    private ProjectActivityEntry ChangeOf(BacklogItem item, ProjectChangeKind kind, string? from = null, string? to = null)
        => new(Now, Actor, kind, item.Id, item.Title, from, to);

    internal static void Record(string projectDir, ProjectActivityEntry entry) => ProjectHistory.Append(ProjectStore.HistoryPath(projectDir), entry);

    /// <summary>Moves a project from the single file of an earlier version into its <c>.nf</c> folder, which keeps that file. Nothing
    /// to do for a project already there.</summary>
    public void UpgradeSchema(string folderName)
    {
        var projectDir = ProjectDirectory(folderName);
        if (ProjectStore.Exists(projectDir)) return;

        var info = LoadProjectFile(projectDir, folderName);
        info.LastUpdate = Now;
        ProjectStore.Create(projectDir, info, new ProjectActivityEntry(Now, Actor, ProjectChangeKind.ProjectUpgraded));
    }

    private string BacklogItemToMarkdown(BacklogItem item)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### [{_config.Resolve(item.StatusKey).Label}] {item.Title}");
        sb.AppendLine($"**ID:** {item.Id}");
        foreach (var fact in ProjectReadouts.ItemFacts(item)) sb.AppendLine(fact);
        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            sb.AppendLine();
            sb.AppendLine(item.Description);
        }
        return sb.ToString();
    }

    // ── Backlog status ──────────────────────────────────────────────────────

    /// <summary>The next status key in the live progression (skipping the terminal/cancel state), or null
    /// when the item's key is not in the progression (invalid, or already at the last non-terminal).</summary>
    private string? NextStatusKey(string currentKey)
    {
        var ordered = _config.BacklogStatuses.Where(s => !s.IsTerminalCancelled).ToList();
        var idx = ordered.FindIndex(s => s.Key == currentKey);
        if (idx < 0 || idx >= ordered.Count - 1) return null;
        return ordered[idx + 1].Key;
    }

    /// <summary>The default status for a new item — the first non-terminal configured status.</summary>
    private string FirstStatusKey()
        => _config.BacklogStatuses.FirstOrDefault(s => !s.IsTerminalCancelled)?.Key ?? "NotStarted";

    /// <summary>True when the "Progress" button can advance this status one step (it is a non-terminal
    /// status with a following non-terminal status).</summary>
    public bool CanProgress(string statusKey) => NextStatusKey(statusKey) is not null;

    /// <summary>Whether an item in this status is finished with: cancelled, or at the last status there is, past which nothing moves it.</summary>
    public bool IsClosed(string statusKey) => _config.Resolve(statusKey).IsValid && NextStatusKey(statusKey) is null;

    /// <summary>Whether an item in this status has been started and not finished.</summary>
    public bool IsUnderWay(string statusKey) => _config.Resolve(statusKey).IsValid && statusKey != FirstStatusKey() && !IsClosed(statusKey);

    /// <summary>Puts <paramref name="item"/> in a status, noting when it closed, or that it is open again.</summary>
    private IReadOnlyList<ProjectActivityEntry> PutInStatus(BacklogItem item, string statusKey)
    {
        if (item.StatusKey == statusKey) return [];
        var from = item.StatusKey;
        item.StatusKey = statusKey;
        item.Closed    = IsClosed(statusKey) ? item.Closed ?? Now : null;
        return [ChangeOf(item, ProjectChangeKind.ItemStatusSet, from, statusKey)];
    }

    /// <summary>Per-status backlog counts, configured order first then any invalid (deleted-key) groups.</summary>
    public IReadOnlyList<(BacklogStatusDef Def, int Count)> BacklogCountsByStatus(ProjectInfo p)
    {
        var result = new List<(BacklogStatusDef, int)>();
        foreach (var def in _config.BacklogStatuses)
        {
            var c = p.Backlog.Count(i => i.StatusKey == def.Key);
            if (c > 0) result.Add((def, c));
        }
        foreach (var g in p.Backlog
                     .Where(i => _config.BacklogStatuses.All(s => s.Key != i.StatusKey))
                     .GroupBy(i => i.StatusKey))
            result.Add((_config.Resolve(g.Key), g.Count()));
        return result;
    }

    /// <summary>A Mermaid <c>pie</c> block of the per-status backlog counts (empty when no items).</summary>
    public string GetBacklogStatusMarkdown(ProjectInfo p)
    {
        var counts = BacklogCountsByStatus(p);
        if (counts.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        sb.AppendLine("```mermaid");
        sb.Append("pie showData title ").AppendLine(Str.Get("Projects.List.StatusChartTitle"));
        foreach (var (def, count) in counts)
            sb.AppendLine($"    \"{def.Label.Replace('"', '\'')}\" : {count}");
        sb.AppendLine("```");
        return sb.ToString();
    }

    // ── Project list / details ─────────────────────────────────────────────

    /// <summary>Returns typed (FolderName, DisplayName) entries for every project folder under the root.</summary>
    public List<(string Folder, string Name)> GetProjectListTyped()
    {
        if (!Directory.Exists(_rootPath)) return [];
        return [.. Directory.GetDirectories(_rootPath)
            .Select(dir =>
            {
                var folder = Path.GetFileName(dir)!;
                try
                {
                    var info = ProjectStore.Exists(dir) ? ProjectStore.ReadHeader(dir, folder) : LoadProjectFile(dir, folder);
                    return (folder, string.IsNullOrWhiteSpace(info.Name) ? folder : info.Name);
                }
                catch (ProjectFileException) { return (folder, folder); }
            })];
    }

    public List<object> GetProjectList()
        => [.. GetProjectListTyped().Select(project => (object)new { Id = project.Folder, project.Name })];

    /// <summary>
    /// Every project under the root as its list shows it: each project's header read, its backlog items counted but not opened. A
    /// project whose file cannot be read is still listed, named after its folder and saying so, and never empties the rest of the
    /// bucket.
    /// </summary>
    public IReadOnlyList<ProjectSummary> GetProjectSummaries()
    {
        if (!Directory.Exists(_rootPath)) return [];

        var summaries = new List<ProjectSummary>();
        foreach (var dir in Directory.GetDirectories(_rootPath))
        {
            var folder = Path.GetFileName(dir);
            try
            {
                if (ProjectStore.Exists(dir))
                    summaries.Add(ProjectSummary.Of(this, folder, ProjectStore.ReadHeader(dir, folder), ProjectStore.CountItems(dir), () => StatusChartOf(dir)));
                else
                {
                    var info = LoadProjectFile(dir, folder);
                    summaries.Add(ProjectSummary.Of(this, folder, info, info.Backlog.Count, () => GetBacklogStatusMarkdown(info)));
                }
            }
            catch (Exception ex) when (ex is ProjectFileException or IOException or UnauthorizedAccessException)
            {
                summaries.Add(ProjectSummary.Unreadable(this, folder, (ex as ProjectFileException)?.Reason ?? ex.Message));
            }
        }
        return summaries;
    }

    /// <summary>The chart of a project's backlog, or why there is none: an item whose file cannot be read.</summary>
    private string StatusChartOf(string projectDir)
    {
        try { return GetBacklogStatusMarkdown(new ProjectInfo { Backlog = ProjectStore.ReadItems(projectDir) }); }
        catch (ProjectFileException ex) { return Str.Format("Projects.File.UnreadableFormat", ex.Reason); }
    }

    public ProjectInfo GetProjectInfo(string folderName) => LoadProject(folderName);

    /// <summary>What the project is known by wherever its folder goes. One whose file was written by hand without an id is given one.</summary>
    public Guid GetProjectId(string folderName)
    {
        var projectDir = WritableProject(folderName);
        var info       = ProjectStore.ReadHeader(projectDir, folderName);
        if (info.Id == Guid.Empty) ProjectStore.WriteHeader(projectDir, info);
        return info.Id;
    }

    /// <summary>When anything in the project last changed, or null for one never written.</summary>
    public DateTime? GetLastUpdate(string folderName)
    {
        var projectDir = ProjectDirectory(folderName);
        return ProjectStore.Exists(projectDir) ? ProjectStore.ReadHeader(projectDir, folderName).LastUpdate : LoadProject(folderName).LastUpdate;
    }

    /// <summary>The project's history, oldest first: every change since it has been kept in its <c>.nf</c> folder.</summary>
    public IReadOnlyList<ProjectActivityEntry> GetActivity(string folderName) => ProjectHistory.Read(ProjectStore.HistoryPath(ProjectDirectory(folderName)));

    public string GetProjectDetails(string folderName)
    {
        var p = LoadProject(folderName);
        var sb = new StringBuilder();
        sb.AppendLine($"# {p.Name}");
        if (!string.IsNullOrWhiteSpace(p.Description))
            sb.AppendLine($"\n## Description\n{p.Description}");
        if (p.CompletionCriteria.Count > 0)
        {
            sb.AppendLine("\n## Completion criteria");
            foreach (var c in p.CompletionCriteria)
                sb.AppendLine($"- [{CompletionStatusLabel(c.Status)}] {c.Text}");
        }
        if (!string.IsNullOrWhiteSpace(p.SolutionFile))
            sb.AppendLine($"\n**Solution File:** {p.SolutionFile}");
        if (p.LastUpdate.HasValue)
            sb.AppendLine($"\n**Last Updated:** {p.LastUpdate:yyyy-MM-dd HH:mm} UTC");

        sb.AppendLine("\n## Backlog");
        var counts = BacklogCountsByStatus(p);
        if (counts.Count == 0) sb.AppendLine("_No backlog items._");
        else foreach (var (def, count) in counts) sb.AppendLine($"- {def.Label}: {count}");
        return sb.ToString();
    }

    /// <summary>
    /// A full AI-facing readout of one project: header + description + completion criteria + every backlog
    /// item (title, status label, markdown detail). Richer than <see cref="GetProjectDetails"/> — which only
    /// gives per-status backlog counts — so a read tool can surface item-level content to the model.
    /// </summary>
    public string GetProjectReadout(string folderName)
    {
        var p = LoadProject(folderName);
        var sb = new StringBuilder();
        sb.AppendLine($"# {p.Name}");
        if (!string.IsNullOrWhiteSpace(p.Description))
            sb.AppendLine($"\n## Description\n{p.Description}");

        sb.AppendLine("\n## Completion criteria");
        if (p.CompletionCriteria.Count == 0) sb.AppendLine("_None._");
        else foreach (var c in p.CompletionCriteria)
            sb.AppendLine($"- [{CompletionStatusLabel(c.Status)}] {c.Text}");

        sb.AppendLine($"\n## Backlog ({p.Backlog.Count} item(s))");
        if (p.Backlog.Count == 0) sb.AppendLine("_No backlog items._");
        else foreach (var item in p.Backlog) sb.Append(BacklogItemToMarkdown(item));

        return sb.ToString();
    }

    private static string CompletionStatusLabel(CompletionStatus s) => s switch
    {
        CompletionStatus.Shouldnt => "shouldn't",
        _ => s.ToString().ToLowerInvariant(),
    };

    // ── Project metadata ───────────────────────────────────────────────────

    public void ModifyProjectHeader(string folderName, string name, string description) =>
        ChangeHeader(folderName, ProjectChangeKind.DetailsEdited, info =>
        {
            if (info.Name == name && info.Description == description) return false;
            info.Name        = name;
            info.Description = description;
            return true;
        });

    /// <summary>Replaces the whole completion-criteria list.</summary>
    public void SetCompletionCriteria(string folderName, List<CompletionCriterion> criteria) =>
        ChangeHeader(folderName, ProjectChangeKind.CriteriaChanged, info =>
        {
            criteria ??= [];
            if (info.CompletionCriteria.Select(c => (c.Text, c.Status)).SequenceEqual(criteria.Select(c => (c.Text, c.Status)))) return false;
            info.CompletionCriteria = criteria;
            return true;
        });

    // ── Backlog ────────────────────────────────────────────────────────────

    public string GetToDos(string folderName)
    {
        var p = LoadProject(folderName);
        if (p.Backlog.Count == 0) return "_No backlog items._";
        var sb = new StringBuilder();
        sb.AppendLine($"## Backlog – {p.Name}");
        foreach (var item in p.Backlog)
            sb.AppendLine(BacklogItemToMarkdown(item));
        return sb.ToString();
    }

    public Guid AddToDo(string folderName, string title, string? description = null, Guid? plan = null)
    {
        var item = new BacklogItem { Title = title, Description = description ?? string.Empty, StatusKey = FirstStatusKey(), Plan = plan };
        AddItem(WritableProject(folderName), item);
        return item.Id;
    }

    /// <summary>Puts <paramref name="item"/> at the end of the backlog.</summary>
    private void AddItem(string projectDir, BacklogItem item)
    {
        var ranked = ProjectStore.ReadItems(projectDir).Where(other => other.Rank < long.MaxValue).ToList();
        item.Rank    = (ranked.Count == 0 ? 0 : ranked[^1].Rank) + ProjectStore.RankStep;
        item.Created = item.Changed = Now;
        ProjectStore.WriteItem(projectDir, item);
        Record(projectDir, ChangeOf(item, ProjectChangeKind.ItemAdded));
    }

    /// <summary>One backlog item as it is on disk now, or null when it is not in the backlog.</summary>
    public BacklogItem? GetToDo(string folderName, Guid id)
    {
        var projectDir = ProjectDirectory(folderName);
        return ProjectStore.Exists(projectDir)
            ? ProjectStore.ReadItem(projectDir, id)
            : LoadProject(folderName).Backlog.FirstOrDefault(item => item.Id == id);
    }

    /// <summary>Saves what an editor holds of an item: its title, detail and what it waits on. An item deleted since the editor read
    /// it goes back in the backlog, as the editor has it, so what was written is not lost with it.</summary>
    public void SaveToDo(string folderName, BacklogItem edited)
    {
        if (GetToDo(folderName, edited.Id) is not null) ModifyToDo(folderName, edited.Id, edited.Title, edited.Description, edited.WaitingOn);
        else AddItem(WritableProject(folderName), edited);
    }

    /// <summary>Advances the item one step through the configured progression; returns the new label.</summary>
    public string ProgressToDo(string folderName, Guid id) =>
        _config.Resolve(ChangeItem(folderName, id, item => PutInStatus(item, NextStatusKey(item.StatusKey) ?? item.StatusKey)).StatusKey).Label;

    /// <summary>Sets the item to any configured status by key (the status dropdown).</summary>
    public void SetToDoStatus(string folderName, Guid id, string statusKey) => ChangeItem(folderName, id, item => PutInStatus(item, statusKey));

    /// <summary>Says who is to do the item.</summary>
    public void AssignToDo(string folderName, Guid id, BacklogAssignee assignee) => ChangeItem(folderName, id, item =>
    {
        if (item.Assignee == assignee) return [];
        var from = item.Assignee;
        item.Assignee = assignee;
        return [ChangeOf(item, ProjectChangeKind.ItemAssigned, ProjectStore.WordOf(from), ProjectStore.WordOf(assignee))];
    });

    /// <summary>Changes what is given of an item, leaving the rest as it is on disk.</summary>
    public void ModifyToDo(string folderName, Guid id, string? title = null, string? description = null, string? waitingOn = null) =>
        ChangeItem(folderName, id, item =>
        {
            var changes = new List<ProjectActivityEntry>();
            if ((title is not null && title != item.Title) || (description is not null && description != item.Description))
            {
                item.Title       = title ?? item.Title;
                item.Description = description ?? item.Description;
                changes.Add(ChangeOf(item, ProjectChangeKind.ItemEdited));
            }
            if (waitingOn?.Trim() is { } waiting && waiting != item.WaitingOn)
            {
                item.WaitingOn = waiting;
                changes.Add(ChangeOf(item, ProjectChangeKind.ItemWaitingOn, to: waiting.Length == 0 ? null : waiting));
            }
            return changes;
        });

    /// <summary>Sets the item to the terminal "cancelled" status (a no-op if none is configured).</summary>
    public void CancelToDo(string folderName, Guid id)
    {
        if (_config.TerminalStatus?.Key is { } terminal) SetToDoStatus(folderName, id, terminal);
    }

    /// <summary>Removes an item from the backlog entirely; nothing to do for one no longer in it.</summary>
    public void RemoveToDo(string folderName, Guid id)
    {
        var projectDir = WritableProject(folderName);
        if (ProjectStore.ReadItem(projectDir, id) is not { } item) return;
        ProjectStore.DeleteItem(projectDir, id);
        Record(projectDir, ChangeOf(item, ProjectChangeKind.ItemDeleted));
    }

    /// <summary>Moves an item to <paramref name="toIndex"/> in the backlog's order — the order it is worked through —
    /// counted once the item is out of its old place, and held inside the backlog. Only the item moved is written, until the ranks
    /// either side of its new place leave no room between them and the whole backlog is ranked afresh.</summary>
    public void MoveToDo(string folderName, Guid id, int toIndex)
    {
        var projectDir = WritableProject(folderName);
        var backlog    = ProjectStore.ReadItems(projectDir);
        var from       = backlog.FindIndex(i => i.Id == id);
        if (from < 0) throw new ArgumentException($"Backlog item {id} not found.");

        var item = backlog[from];
        backlog.RemoveAt(from);
        var to = Math.Clamp(toIndex, 0, backlog.Count);
        if (to == from) return;
        backlog.Insert(to, item);

        var before = to == 0 ? 0 : backlog[to - 1].Rank;
        var after  = to == backlog.Count - 1 ? Math.Min(before, long.MaxValue - 2 * ProjectStore.RankStep) + 2 * ProjectStore.RankStep : backlog[to + 1].Rank;
        if (after - before > 1 && before < long.MaxValue - 2 * ProjectStore.RankStep)
        {
            item.Rank = before + (after - before) / 2;
            ProjectStore.WriteItem(projectDir, item);
        }
        else
            for (var i = 0; i < backlog.Count; i++)
            {
                if (backlog[i].Rank == (i + 1) * ProjectStore.RankStep) continue;
                backlog[i].Rank = (i + 1) * ProjectStore.RankStep;
                ProjectStore.WriteItem(projectDir, backlog[i]);
            }

        Record(projectDir, ChangeOf(item, ProjectChangeKind.ItemMoved));
    }

    // ── File system ────────────────────────────────────────────────────────

    public string GetProjectFileStructure(string folderName)
    {
        var root = Path.Combine(_rootPath, folderName);
        if (!Directory.Exists(root)) throw new ArgumentException($"Project folder '{folderName}' not found.");
        var tree = BuildFileTree(root, depth: 0);
        return JsonSerializer.Serialize(tree, _jsonWriteOptions);
    }

    private const int MaxDepth = 4;
    private const int MaxItemsBeforeSummary = 20;

    private static object BuildFileTree(string dir, int depth)
    {
        var name = Path.GetFileName(dir);
        var summaryPath = Path.Combine(dir, ".aisummary");
        string? summary = File.Exists(summaryPath) ? File.ReadAllText(summaryPath) : null;

        object subdirectories = BuildSubdirectories(dir, depth);

        if (summary is not null)
            return new { name, summary, subdirectories };

        var allFiles = Directory.GetFiles(dir)
            .Where(f => Path.GetFileName(f) != ".aisummary")
            .Select(Path.GetFileName)
            .ToList();

        object files;
        if (allFiles.Count > MaxItemsBeforeSummary)
        {
            files = allFiles
                .GroupBy(f => Path.GetExtension(f!).ToLowerInvariant().TrimStart('.') is { Length: > 0 } ext ? $"*.{ext}" : "*")
                .Select(g => new { type = g.Key, count = g.Count() })
                .ToList<object>();
        }
        else
        {
            files = allFiles!;
        }

        return new { name, files, subdirectories };
    }

    private static object BuildSubdirectories(string dir, int depth)
    {
        var dirs = Directory.GetDirectories(dir).Where(d => Path.GetFileName(d) != ProjectStore.FolderName).ToArray();   // the project's own record, not its work
        if (dirs.Length > MaxItemsBeforeSummary)
            return new { subfolderCount = dirs.Length };

        if (depth >= MaxDepth - 1)
            return dirs.Select(d => new { name = Path.GetFileName(d) }).ToList<object>();

        return dirs.Select(d => BuildFileTree(d, depth + 1)).ToList<object>();
    }

    public List<string> GetProjectDirectoryFileList(string folderName, string relativePath)
    {
        var dir = Path.Combine(_rootPath, folderName, relativePath);
        if (!Directory.Exists(dir)) throw new ArgumentException($"Directory '{relativePath}' not found.");
        return Directory.GetFiles(dir).Select(Path.GetFileName).ToList()!;
    }

    public string GetProjectFileContents(string folderName, string relativePath)
    {
        var filePath = ResolveProjectPath(folderName, relativePath);
        if (!File.Exists(filePath)) throw new ArgumentException($"File '{relativePath}' not found.");
        var info = new FileInfo(filePath);
        if (info.Length > 100 * 1024)
            throw new InvalidOperationException($"File is {info.Length / 1024} KB, which exceeds the 100 KB limit. Use GetPartialProjectFileContents instead.");
        return File.ReadAllText(filePath);
    }

    public object GetPartialProjectFileContents(string folderName, string relativePath, int chunkIndex = 0)
    {
        var filePath = ResolveProjectPath(folderName, relativePath);
        if (!File.Exists(filePath)) throw new ArgumentException($"File '{relativePath}' not found.");

        var isBinary = IsBinaryFile(filePath);
        if (isBinary)
        {
            const int blockSize = 1024;
            using var fs = File.OpenRead(filePath);
            var totalChunks = (int)Math.Ceiling((double)fs.Length / blockSize);
            fs.Seek((long)chunkIndex * blockSize, SeekOrigin.Begin);
            var buffer = new byte[Math.Min(blockSize, fs.Length - fs.Position)];
            var read = fs.Read(buffer, 0, buffer.Length);
            return new
            {
                chunkIndex,
                totalChunks,
                hasMore = chunkIndex < totalChunks - 1,
                content = Convert.ToBase64String(buffer, 0, read),
            };
        }
        else
        {
            const int linesPerChunk = 400;
            var lines = File.ReadAllLines(filePath);
            var totalChunks = (int)Math.Ceiling((double)lines.Length / linesPerChunk);
            var chunk = lines.Skip(chunkIndex * linesPerChunk).Take(linesPerChunk).ToArray();
            return new
            {
                chunkIndex,
                totalChunks,
                hasMore = chunkIndex < totalChunks - 1,
                content = string.Join(Environment.NewLine, chunk),
            };
        }
    }

    private static bool IsBinaryFile(string filePath)
    {
        var buffer = new byte[8192];
        using var fs = File.OpenRead(filePath);
        var read = fs.Read(buffer, 0, buffer.Length);
        return buffer.Take(read).Any(b => b == 0);
    }

    // ── Transaction management ──────────────────────────────────────────────

    public string StartTransaction(string folderName)
    {
        var projectRoot = Path.GetFullPath(Path.Combine(_rootPath, folderName));
        if (!Directory.Exists(projectRoot)) throw new ArgumentException($"Project folder '{folderName}' not found.");
        return _txService.StartTransaction(folderName, projectRoot);
    }

    public void CompleteTransaction(string transactionId) => _txService.Complete(transactionId);

    public string AbandonTransaction(string transactionId) => _txService.Abandon(transactionId);

    // ── Anchor-based editing ───────────────────────────────────────────────

    public List<string> FindAndLabel(string transactionId, string folderName, string relativePath, string searchString, string anchorBaseName)
    {
        var absPath = ResolveProjectPath(folderName, relativePath);
        return _txService.FindAndLabel(transactionId, absPath, searchString, anchorBaseName);
    }

    public string AnchorReplace(string transactionId, string anchorName, string newContent) =>
        _txService.AnchorReplace(transactionId, anchorName, newContent);

    public string AnchorDelete(string transactionId, string anchorName) =>
        _txService.AnchorDelete(transactionId, anchorName);

    public string AnchorInsertAfter(string transactionId, string anchorName, string content) =>
        _txService.AnchorInsertAfter(transactionId, anchorName, content);

    // ── File manipulation (transactional) ─────────────────────────────────

    public void DeleteProjectFile(string transactionId, string folderName, string relativePath)
    {
        var filePath = ResolveProjectPath(folderName, relativePath);
        if (!File.Exists(filePath)) throw new ArgumentException($"File '{relativePath}' not found.");
        _txService.BackupAndDelete(transactionId, filePath);
    }

    public void MoveProjectFile(string transactionId, string folderName, string sourceRelativePath, string destinationRelativePath)
    {
        var source = ResolveProjectPath(folderName, sourceRelativePath);
        var destination = ResolveProjectPath(folderName, destinationRelativePath);
        if (!File.Exists(source)) throw new ArgumentException($"Source file '{sourceRelativePath}' not found.");
        if (File.Exists(destination)) throw new InvalidOperationException($"Destination '{destinationRelativePath}' already exists.");
        _txService.BackupAndMove(transactionId, source, destination);
    }

    public string ReplaceProjectFileContents(string transactionId, string folderName, string relativePath, string oldString, string newString)
    {
        var filePath = ResolveProjectPath(folderName, relativePath);
        if (!File.Exists(filePath)) throw new ArgumentException($"File '{relativePath}' not found.");

        var content = File.ReadAllText(filePath);
        var firstIndex = content.IndexOf(oldString, StringComparison.Ordinal);
        if (firstIndex == -1) throw new ArgumentException("The search string was not found in the file.");
        var secondIndex = content.IndexOf(oldString, firstIndex + oldString.Length, StringComparison.Ordinal);
        if (secondIndex != -1) throw new InvalidOperationException("The search string matches more than one location. Provide a more specific string to ensure a unique match.");

        var updated = string.Concat(content.AsSpan(0, firstIndex), newString, content.AsSpan(firstIndex + oldString.Length));
        _txService.BackupAndWrite(transactionId, filePath, updated);

        var lines = updated.Split('\n');
        var charCount = 0;
        var editLine = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            charCount += lines[i].Length + 1;
            if (charCount > firstIndex) { editLine = i; break; }
        }
        var contextStart = Math.Max(0, editLine - 3);
        var contextEnd = Math.Min(lines.Length - 1, editLine + 3);
        var contextLines = lines[contextStart..(contextEnd + 1)];

        var sb = new StringBuilder();
        sb.AppendLine($"**Replaced in** `{relativePath}` **at line ~{editLine + 1}:**");
        sb.AppendLine("```");
        for (var i = 0; i < contextLines.Length; i++)
            sb.AppendLine($"{contextStart + i + 1,4}: {contextLines[i].TrimEnd('\r')}");
        sb.AppendLine("```");
        return sb.ToString();
    }

    public void WriteNewProjectFile(string transactionId, string folderName, string relativePath, string contents)
    {
        var filePath = ResolveProjectPath(folderName, relativePath);
        if (File.Exists(filePath)) throw new InvalidOperationException($"File '{relativePath}' already exists. Use ReplaceProjectFileContents to modify an existing file.");
        _txService.BackupAndWrite(transactionId, filePath, contents);
    }

    /// <summary>Resolves and validates a file path within a project folder, preventing path traversal outside the project root.</summary>
    private string ResolveProjectPath(string folderName, string relativePath)
    {
        var projectRoot = Path.GetFullPath(Path.Combine(_rootPath, folderName));
        var resolved = Path.GetFullPath(Path.Combine(projectRoot, relativePath));
        if (!resolved.StartsWith(projectRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !resolved.Equals(projectRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Path '{relativePath}' resolves outside the project folder.");
        return resolved;
    }

    /// <summary>Resolves and validates a directory path within a project folder, preventing path traversal outside the project root.</summary>
    private string ResolveProjectDirectory(string folderName, string relativePath)
    {
        var projectRoot = Path.GetFullPath(Path.Combine(_rootPath, folderName));
        var resolved = Path.GetFullPath(Path.Combine(projectRoot, relativePath));
        if (!resolved.StartsWith(projectRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            && !resolved.Equals(projectRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Path '{relativePath}' resolves outside the project folder.");
        return resolved;
    }

    // ── AI summaries ───────────────────────────────────────────────────────

    public void GenerateSummaryForFolder(string transactionId, string folderName, string relativePath, string description)
    {
        var dir = ResolveProjectDirectory(folderName, relativePath);
        if (!Directory.Exists(dir)) throw new ArgumentException($"Directory '{relativePath}' not found.");
        var summaryPath = Path.Combine(dir, ".aisummary");
        _txService.BackupAndWrite(transactionId, summaryPath, description);
        File.SetAttributes(summaryPath, File.GetAttributes(summaryPath) | FileAttributes.Hidden);
    }

    public void DeleteSummaryForFolder(string transactionId, string folderName, string relativePath)
    {
        var dir = ResolveProjectDirectory(folderName, relativePath);
        var summaryPath = Path.Combine(dir, ".aisummary");
        if (!File.Exists(summaryPath)) return;
        _txService.BackupAndDelete(transactionId, summaryPath);
    }

    // ── Direct summary helpers (no transaction) ────────────────────────────

    public string? ReadDirectorySummary(string directoryPath)
    {
        var path = Path.Combine(directoryPath, ".aisummary");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public void WriteDirectorySummary(string directoryPath, string text)
    {
        var path = Path.Combine(directoryPath, ".aisummary");
        if (File.Exists(path))
            File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, text);
        try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); }
        catch (UnauthorizedAccessException) { /* best-effort; write already succeeded */ }
    }
}
