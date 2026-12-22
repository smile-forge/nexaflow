using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project's tasks for the assistant, a markdown file each in its <c>tasks</c> folder, and the runs of them, a JSON file each in
/// <c>runs</c>. All of a run that matters is on disk as it goes, so whatever shows or resumes it needs nothing of what ran it.
/// </summary>
[LocalDiskOnly("the .nf folder of a project under the projects folder chosen in the Projects settings")]
public sealed class AgentTasks(ProjectOperations ops, string folderName)
{
    /// <summary>How many runs are listed, newest first.</summary>
    private const int RunsShown = 50;

    /// <summary>How many changed files a run lists.</summary>
    private const int FilesListed = 200;

    private static readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
    };

    private string ProjectDir => Path.Combine(ops.RootPath, folderName);
    private string TaskPath(Guid id) => Path.Combine(ProjectStore.TasksFolderOf(ProjectDir), id.ToString("D") + ".md");
    private string RunPath(Guid id)  => Path.Combine(ProjectStore.RunsFolderOf(ProjectDir), id.ToString("D") + ".json");
    private string LockPath          => Path.Combine(ProjectStore.RunsFolderOf(ProjectDir), "running.lock");

    // ── Tasks ──

    /// <summary>Every task, by title, and the names of the files that cannot be read as one.</summary>
    public (IReadOnlyList<AgentTask> Tasks, IReadOnlyList<string> Unreadable) Read()
    {
        var folder = ProjectStore.TasksFolderOf(ProjectDir);
        if (!Directory.Exists(folder)) return ([], []);
        var tasks      = new List<AgentTask>();
        var unreadable = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.md"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id)) continue;   // a person's own file
            try { if (Find(id) is { } task) tasks.Add(task); }
            catch (ProjectFileException) { unreadable.Add(Path.GetFileName(path)); }
        }
        return ([.. tasks.OrderBy(task => task.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(task => task.Id)], unreadable);
    }

    /// <exception cref="ProjectFileException">Its file cannot be read.</exception>
    public AgentTask? Find(Guid id) => ProjectStore.Reading(TaskPath(id), text =>
    {
        var file = HeadedMarkdown.Parse(text);
        return new AgentTask
        {
            Id      = id,
            Title   = file["title"] ?? string.Empty,
            Text    = file.Body,
            Item    = Guid.TryParse(file["item"], out var item) ? item : null,
            May     = Permissions(file["may"]),
            Minutes = int.TryParse(file["minutes"], out var minutes) && minutes > 0 ? minutes : AgentTask.UsualMinutes,
            Steps   = int.TryParse(file["steps"], out var steps) && steps > 0 ? steps : AgentTask.UsualSteps,
            By      = Enum.TryParse<ProjectActor>(file["by"], ignoreCase: true, out var by) ? by : ProjectActor.Person,
            Created = ProjectStore.Time(file["created"]),
            Changed = ProjectStore.Time(file["changed"]),
        };
    });

    /// <summary>What <paramref name="words"/> allow; a word not known here allows nothing.</summary>
    private static HashSet<TaskPermission> Permissions(string? words) =>
        [.. (words ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => Enum.TryParse<TaskPermission>(word, ignoreCase: true, out var may) && Enum.IsDefined(may) ? may : (TaskPermission?)null).OfType<TaskPermission>()];

    /// <exception cref="ProjectFileException">A file cannot be read or written.</exception>
    public AgentTask Save(AgentTask edited)
    {
        var project = ops.WritableProject(folderName);
        var before  = Find(edited.Id);
        edited.By      = before?.By ?? ops.Actor;
        edited.Created = before?.Created ?? ops.Now;
        edited.Changed = ops.Now;

        var file = ProjectStore.Reading(TaskPath(edited.Id), HeadedMarkdown.Parse) ?? new HeadedMarkdown();
        file["title"]   = edited.Title;
        file["item"]    = edited.Item?.ToString("D");
        file["may"]     = edited.May.Count == 0 ? null : string.Join(", ", edited.May.Order().Select(may => may.ToString().ToLowerInvariant()));
        file["minutes"] = edited.Minutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        file["steps"]   = edited.Steps.ToString(System.Globalization.CultureInfo.InvariantCulture);
        file["by"]      = edited.By.ToString().ToLowerInvariant();
        file["created"] = ProjectStore.Text(edited.Created);
        file["changed"] = ProjectStore.Text(edited.Changed);
        file.Body       = edited.Text;
        ProjectStore.Replace(TaskPath(edited.Id), file.ToString());

        Record(project, before is null ? ProjectChangeKind.TaskAdded : ProjectChangeKind.TaskEdited, edited.Id, edited.Title);
        return edited;
    }

    /// <summary>Deletes a task; the runs of it stay. Nothing to do for one that is not there.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be read or deleted.</exception>
    public void Delete(Guid id)
    {
        var project = ops.WritableProject(folderName);
        if (Find(id) is not { } task) return;
        ProjectStore.Delete(TaskPath(id));
        Record(project, ProjectChangeKind.TaskDeleted, id, task.Title);
    }

    // ── Runs ──

    /// <summary>The runs, newest first. One left live by a Nexaflow that has gone is said to be interrupted; one that cannot be read is
    /// passed over.</summary>
    public IReadOnlyList<AgentTaskRun> Runs()
    {
        var folder = ProjectStore.RunsFolderOf(ProjectDir);
        if (!Directory.Exists(folder)) return [];
        var runs = new List<AgentTaskRun>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            try { if (ProjectStore.Reading(path, text => JsonSerializer.Deserialize<AgentTaskRun>(text, _json) ?? throw new InvalidDataException("it holds no run.")) is { } run) runs.Add(run); }
            catch (ProjectFileException) { }

        if (runs.Any(run => run.IsLive) && !IsHeld())
            foreach (var run in runs.Where(run => run.IsLive)) (run.State, run.Question) = (TaskRunState.Interrupted, null);
        return [.. runs.OrderByDescending(run => run.Started).Take(RunsShown)];
    }

    /// <exception cref="ProjectFileException">Its file cannot be written.</exception>
    public void Save(AgentTaskRun run) => ProjectStore.Replace(RunPath(run.Id), JsonSerializer.Serialize(run, _json));

    /// <summary>
    /// Takes the project's one place for a run, held until the result is disposed or the process ends: tasks work on the same files,
    /// so two at once — here, in another window, or in another process — would undo each other. Null when it is taken.
    /// </summary>
    public IDisposable? Hold()
    {
        try
        {
            Directory.CreateDirectory(ProjectStore.RunsFolderOf(ProjectDir));
            return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private bool IsHeld()
    {
        try
        {
            using var free = new FileStream(LockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Notes in the project's history that a run began or ended.</summary>
    public void RecordRun(AgentTaskRun run, bool started) =>
        ProjectOperations.Record(ProjectDir, new ProjectActivityEntry(ops.Now, started ? ProjectActor.Person : ProjectActor.Agent,
            started ? ProjectChangeKind.TaskStarted : ProjectChangeKind.TaskEnded, run.Task, run.Title, null, started ? null : run.State.ToString()));

    /// <summary>The project's files created or changed since <paramref name="since"/>, by their paths in its folder: Nexaflow's own
    /// record and Git's left out.</summary>
    public IReadOnlyList<string> FilesChangedSince(DateTime since)
    {
        var found   = new List<string>();
        var folders = new Stack<string>([ProjectDir]);
        while (folders.TryPop(out var folder) && found.Count < FilesListed)
            try
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                    if ((file.LastWriteTimeUtc >= since || file.CreationTimeUtc >= since) && found.Count < FilesListed)
                        found.Add(Path.GetRelativePath(ProjectDir, file.FullName).Replace('\\', '/'));
                foreach (var inner in new DirectoryInfo(folder).EnumerateDirectories())
                    if (inner.Name is not (ProjectStore.FolderName or ".git") && !inner.Attributes.HasFlag(FileAttributes.ReparsePoint)) folders.Push(inner.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // a folder that cannot be listed says nothing
        return [.. found.Order(StringComparer.OrdinalIgnoreCase)];
    }

    private void Record(string project, ProjectChangeKind kind, Guid id, string title) =>
        ProjectOperations.Record(project, new ProjectActivityEntry(ops.Now, ops.Actor, kind, id, title));
}
