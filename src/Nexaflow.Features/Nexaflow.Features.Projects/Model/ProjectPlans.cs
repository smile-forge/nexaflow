using System.IO;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project's plans, a markdown file each in its <c>plans</c> folder. A plan is written as a draft; agreeing it, which only the
/// person does, puts its steps in the backlog, and from then on the plan stands where those items stand.
/// </summary>
[LocalDiskOnly("the .nf folder of a project under the projects folder chosen in the Projects settings")]
public sealed class ProjectPlans(ProjectOperations ops, string folderName)
{
    private string Folder => ProjectStore.PlansFolderOf(Path.Combine(ops.RootPath, folderName));
    private string PathOf(Guid id) => Path.Combine(Folder, id.ToString("D") + ".md");

    /// <summary>Every plan, the newest first, and the names of the files that cannot be read as one.</summary>
    public (IReadOnlyList<ProjectPlan> Plans, IReadOnlyList<string> Unreadable) Read()
    {
        if (!Directory.Exists(Folder)) return ([], []);
        var plans      = new List<ProjectPlan>();
        var unreadable = new List<string>();
        foreach (var path in Directory.EnumerateFiles(Folder, "*.md"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id)) continue;   // a person's own file
            try { if (Find(id) is { } plan) plans.Add(plan); }
            catch (ProjectFileException) { unreadable.Add(Path.GetFileName(path)); }
        }
        return ([.. plans.OrderByDescending(plan => plan.Created).ThenBy(plan => plan.Id)], unreadable);
    }

    /// <summary>One plan, or null when there is none with that id.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be read.</exception>
    public ProjectPlan? Find(Guid id) => ProjectStore.Reading(PathOf(id), text =>
    {
        var file = HeadedMarkdown.Parse(text);
        return new ProjectPlan
        {
            Id      = id,
            Title   = file["title"] ?? string.Empty,
            Text    = file.Body,
            Item    = Guid.TryParse(file["item"], out var item) ? item : null,
            By      = Enum.TryParse<ProjectActor>(file["by"], ignoreCase: true, out var by) ? by : ProjectActor.Person,
            Created = ProjectStore.Time(file["created"]),
            Changed = ProjectStore.Time(file["changed"]),
            Agreed  = ProjectStore.Time(file["agreed"]),
        };
    });

    /// <summary>Saves a plan's title, text and item, adding it when it is not there. Whether it is agreed is not changed.</summary>
    /// <exception cref="ProjectFileException">A file cannot be read or written.</exception>
    public ProjectPlan Save(ProjectPlan edited)
    {
        var project = ops.WritableProject(folderName);
        var before  = Find(edited.Id);
        edited.By      = before?.By ?? ops.Actor;
        edited.Created = before?.Created ?? ops.Now;
        edited.Agreed  = before is null ? edited.Agreed : before.Agreed;
        edited.Changed = ops.Now;
        Write(edited);
        Record(project, edited, before is null ? ProjectChangeKind.PlanAdded : ProjectChangeKind.PlanEdited);
        return edited;
    }

    /// <summary>
    /// Agrees a draft: each of its steps becomes an item at the end of the backlog, in order. The plan is marked last and a step
    /// already in the backlog is not added again, so one cut short is finished by agreeing it again.
    /// </summary>
    /// <param name="shown">The text the person was shown and said yes to. When the plan no longer says that, it is left a draft: nobody
    /// agreed to what it says now.</param>
    /// <exception cref="ArgumentException">There is no such plan.</exception>
    /// <exception cref="ProjectFileException">A file cannot be read or written.</exception>
    public ProjectPlan Agree(Guid id, string shown)
    {
        var project = ops.WritableProject(folderName);
        var plan    = Find(id) ?? throw new ArgumentException($"Plan {id} not found.");
        if (plan.Agreed is not null || plan.Text != shown) return plan;

        var there = ops.GetProjectInfo(folderName).Backlog.Where(item => item.Plan == id).Select(item => item.Title).ToHashSet(StringComparer.Ordinal);
        foreach (var step in ProjectPlan.StepsIn(plan.Text))
            if (there.Add(step.Title)) ops.AddToDo(folderName, step.Title, step.Detail, id);

        plan.Agreed = ops.Now;
        Write(plan);
        Record(project, plan, ProjectChangeKind.PlanAgreed);
        return plan;
    }

    /// <summary>Deletes a plan; the items it became stay. Nothing to do for one that is not there.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be read or deleted.</exception>
    public void Delete(Guid id)
    {
        var project = ops.WritableProject(folderName);
        if (Find(id) is not { } plan) return;
        ProjectStore.Delete(PathOf(id));
        Record(project, plan, ProjectChangeKind.PlanDeleted);
    }

    /// <summary>Where <paramref name="plan"/> stands, by the statuses of the backlog items it became. An agreed plan whose items have
    /// all been deleted, or that had no steps, is only agreed.</summary>
    public PlanState StateOf(ProjectPlan plan, IEnumerable<BacklogItem> backlog)
    {
        if (plan.Agreed is null) return PlanState.Draft;
        var items = backlog.Where(item => item.Plan == plan.Id).ToList();
        if (items.Count > 0 && items.All(item => ops.IsClosed(item.StatusKey))) return PlanState.Done;
        return items.Any(item => ops.IsClosed(item.StatusKey) || ops.IsUnderWay(item.StatusKey)) ? PlanState.UnderWay : PlanState.Agreed;
    }

    private void Write(ProjectPlan plan)
    {
        var file = ProjectStore.Reading(PathOf(plan.Id), HeadedMarkdown.Parse) ?? new HeadedMarkdown();
        file["title"]   = plan.Title;
        file["item"]    = plan.Item?.ToString("D");
        file["by"]      = plan.By.ToString().ToLowerInvariant();
        file["created"] = ProjectStore.Text(plan.Created);
        file["changed"] = ProjectStore.Text(plan.Changed);
        file["agreed"]  = ProjectStore.Text(plan.Agreed);
        file.Body       = plan.Text;
        ProjectStore.Replace(PathOf(plan.Id), file.ToString());
    }

    private void Record(string project, ProjectPlan plan, ProjectChangeKind kind) =>
        ProjectOperations.Record(project, new ProjectActivityEntry(ops.Now, ops.Actor, kind, plan.Id, plan.Title));
}
