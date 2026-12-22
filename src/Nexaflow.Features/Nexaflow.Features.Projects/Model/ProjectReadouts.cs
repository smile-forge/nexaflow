using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// What the assistant is told about projects: each page's context, what its read tools answer and what a search's hits
/// say — in English whatever the display language, since it is read by a model, not shown to the user.
/// </summary>
public static class ProjectReadouts
{
    /// <summary>How many projects the list page's context names before it only counts the rest.</summary>
    private const int ProjectsNamed = 40;

    /// <summary>How many backlog items the detail page's context names.</summary>
    private const int ItemsNamed = 12;

    /// <summary>How many completion criteria the detail page's context names.</summary>
    private const int CriteriaNamed = 8;

    private const string ReadToolsHint =
        "Use list_projects for every project, or read_project to read a project's description, completion criteria and backlog items.";

    /// <summary>The project list page as the assistant sees it: the bucket, each project with its backlog count and the
    /// start of its description, and which one is selected.</summary>
    public static string ListContext(bool enabled, ProjectBucket bucket, IReadOnlyList<ProjectSummary> projects, ProjectSummary? selected)
    {
        if (projects.Count == 0)
            return enabled
                ? $"Projects list ({bucket}): no projects."
                : "Projects list: no projects (the feature is disabled for this workspace).";

        var lines    = projects.Take(ProjectsNamed).Select(p => $"• {p.DisplayName} ({p.CountsForModel}){PreviewTail(p)}");
        var more     = projects.Count > ProjectsNamed ? $"\n(+{projects.Count - ProjectsNamed} more)" : string.Empty;
        var selector = selected is { } s ? $" Selected: '{s.DisplayName}'." : string.Empty;

        return $"Projects list ({bucket}): {projects.Count} project(s).{selector}\n"
             + string.Join("\n", lines) + more + "\n" + ReadToolsHint;
    }

    /// <summary>What <c>list_projects</c> answers: every project of the bucket, one a line.</summary>
    public static string ProjectList(IReadOnlyList<ProjectSummary> projects) =>
        string.Join("\n", projects.Select(p =>
            $"- {p.DisplayName} [{p.FolderName}] ({p.CountsForModel}, updated {ProjectTimes.Shown(p.LastUpdate)}){PreviewTail(p)}"));

    /// <summary>A project a search found: its folder name is the id <c>read_project</c> already speaks.</summary>
    public static SearchHit ProjectHit(ProjectSummary project) => new(
        project.FolderName,
        project.DisplayName,
        string.IsNullOrWhiteSpace(project.DescriptionPreview) ? project.CountsForModel : project.DescriptionPreview);

    /// <summary>One backlog item as the detail page shows it to the assistant.</summary>
    public readonly record struct BacklogLine(string Title, string StatusLabel, BacklogAssignee Assignee, string WaitingOn);

    /// <summary>The project detail page as the assistant sees it: the project, the start of its description, its
    /// completion criteria and its backlog with each item's status.</summary>
    public static string DetailContext(string projectName, bool needsUpgrade, string description,
                                       IReadOnlyList<CompletionCriterion> criteria, IReadOnlyList<BacklogLine> backlog)
    {
        if (string.IsNullOrEmpty(projectName)) return "Project detail: no project loaded.";

        var parts = new List<string>
        {
            $"Project '{projectName}'" + (needsUpgrade ? " (legacy format, read-only until upgraded)" : string.Empty) + ".",
        };

        if (!string.IsNullOrWhiteSpace(description))
            parts.Add("Description: " + Truncate(description, 280));

        if (criteria.Count > 0)
            parts.Add($"Completion criteria ({criteria.Count}): "
                + string.Join("; ", criteria.Take(CriteriaNamed).Select(c => $"[{c.Status}] {Truncate(c.Text, 60)}")) + ".");

        parts.Add(backlog.Count == 0
            ? "No backlog items."
            : $"{backlog.Count} backlog item(s): "
              + string.Join("; ", backlog.Take(ItemsNamed).Select(b => $"{Truncate(b.Title, 50)} [{b.StatusLabel}{(b.Assignee == BacklogAssignee.Nobody ? string.Empty : $", for {AssigneeWord(b.Assignee)}")}{(b.WaitingOn.Length == 0 ? string.Empty : $", waiting on {Truncate(b.WaitingOn, 40)}")}]"))
              + (backlog.Count > ItemsNamed ? "; …" : string.Empty) + ".");

        parts.Add("Use read_project for the full description, criteria and backlog detail, or read_backlog_item to read a single item.");
        return string.Join(" ", parts);
    }

    /// <summary>The project detail page while the project cannot be read.</summary>
    public static string UnreadableContext(string projectName, string reason) =>
        $"Project '{projectName}': it cannot be read ({reason}). The page is read-only and its files are left as they are, "
      + "so nothing in this project can be changed here until they are repaired.";

    /// <summary>What <c>read_backlog_item</c> answers: the item's status, title, id, who it is for and its whole markdown detail.</summary>
    public static string BacklogItem(BacklogItem item, string statusLabel) =>
        $"### [{statusLabel}] {item.Title}\n**ID:** {item.Id}\n" + string.Concat(ItemFacts(item).Select(fact => fact + "\n")) + "\n"
      + (string.IsNullOrWhiteSpace(item.Description) ? "_No detail._" : item.Description);

    /// <summary>What is known of an item beside its title and detail — who it is for, what holds it up, its dates — a line each,
    /// and none for what is not known.</summary>
    public static IEnumerable<string> ItemFacts(BacklogItem item)
    {
        if (item.Assignee != BacklogAssignee.Nobody)
            yield return $"**Assigned to:** {AssigneeWord(item.Assignee)}";
        if (item.WaitingOn.Length > 0) yield return $"**Waiting on:** {item.WaitingOn}";

        var dates = new[] { ("added", item.Created), ("last changed", item.Changed), ("closed", item.Closed) }
            .Where(date => date.Item2 is not null)
            .Select(date => $"{date.Item1} {ProjectTimes.Shown(date.Item2)}");
        if (string.Join(", ", dates) is { Length: > 0 } said) yield return $"**Dates:** {said}";
    }

    /// <summary>Who an item is for, as the assistant reads and writes it: "me" would be whichever of the two is speaking.</summary>
    public static string AssigneeWord(BacklogAssignee assignee) => assignee switch
    {
        BacklogAssignee.Me    => "user",
        BacklogAssignee.Agent => "agent",
        _                     => "nobody",
    };

    /// <summary>What <c>read_project_history</c> answers: the last <paramref name="count"/> changes, newest first, a line each.</summary>
    public static string History(IReadOnlyList<ProjectActivityEntry> entries, ProjectsConfig config, int count)
    {
        if (entries.Count == 0) return "No changes are recorded for this project yet.";
        var shown = entries.Reverse().Take(count).Select(entry =>
            $"- {ProjectTimes.Shown(entry.At)} {(entry.By == ProjectActor.Agent ? "agent" : "user")}: {Change(entry, config)}");
        return string.Join("\n", shown) + (entries.Count > count ? $"\n({entries.Count - count} earlier change(s) not shown)" : string.Empty);
    }

    /// <summary>What <c>read_project_conversations</c> answers: each conversation, what it came to and what was decided in it.</summary>
    public static string Conversations(IReadOnlyList<LinkedConversation> conversations) => conversations.Count == 0
        ? "No conversations have been started from this project."
        : string.Join("\n\n", conversations.Select(one =>
            $"### {one.Title}\n**ID:** {one.Id}\n**Started:** {ProjectTimes.Shown(one.StartedAt)}\n"
            + (one.Summary.Length > 0 ? one.Summary : "_Not summarised yet._")
            + string.Concat(one.Decisions.Select(decision => $"\n- Decided: {decision}"))));

    public static string StateWord(PlanState state) => state switch
    {
        PlanState.Draft    => "draft, not agreed yet",
        PlanState.Agreed   => "agreed, not started",
        PlanState.UnderWay => "in progress",
        _                  => "done",
    };

    /// <summary>The project's plans by title, each with where it stands.</summary>
    public static string Plans(IReadOnlyList<(string Title, PlanState State)> plans) => plans.Count == 0
        ? "The project has no plans."
        : $"Plans ({plans.Count}, read_plan reads one): " + string.Join("; ", plans.Select(plan => $"'{plan.Title}' [{StateWord(plan.State)}]")) + ".";

    /// <summary>What <c>read_plan</c> answers: where the plan stands, its text, and the items it became.</summary>
    public static string Plan(ProjectPlan plan, PlanState state, IReadOnlyList<(string Title, string Status)> items) =>
        $"### {plan.Title}\n**ID:** {plan.Id}\n**State:** {StateWord(state)}\n\n{plan.Text}"
      + (items.Count == 0 ? string.Empty : "\n\n**In the backlog:**\n" + string.Join("\n", items.Select(item => $"- [{item.Status}] {item.Title}")));

    /// <summary>What <c>read_tasks</c> answers when none is named: each task, and how its last run went.</summary>
    public static string Tasks(IReadOnlyList<(AgentTask Task, AgentTaskRun? Last)> tasks) => tasks.Count == 0
        ? "The project has no tasks."
        : string.Join("\n", tasks.Select(one => $"- '{one.Task.Title}' ({one.Task.Id}): {RunLine(one.Last)}"));

    /// <summary>What <c>read_tasks</c> answers for one: what it says, what it may do, and its last run's report.</summary>
    public static string Task(AgentTask task, AgentTaskRun? last) =>
        $"### {task.Title}\n**ID:** {task.Id}\n**May without asking:** {(task.May.Count == 0 ? "nothing" : string.Join(", ", task.May.Order().Select(may => may.ToString().ToLowerInvariant())))}"
      + $"\n**Limits:** {task.Minutes} minutes, {task.Steps} steps\n**Last run:** {RunLine(last)}\n\n{task.Text}"
      + (last is null || last.Report.Length == 0 ? string.Empty : $"\n\n**Its report:**\n{last.Report}")
      + (last is null || last.Files.Count == 0 ? string.Empty : $"\n\n**Files changed while it ran:**\n{string.Join("\n", last.Files.Select(file => $"- {file}"))}");

    private static string RunLine(AgentTaskRun? run) => run is null ? "never run"
        : $"{run.State switch
        {
            TaskRunState.LimitReached => "stopped at its limit",
            TaskRunState.Waiting      => "waiting for the user's answer",
            _                         => run.State.ToString().ToLowerInvariant(),
        }}, started {ProjectTimes.Shown(run.Started)}{(run.IsLive ? string.Empty : run.Reviewed ? ", looked over by the user" : ", not looked over yet")}";

    /// <summary>How many notes are read out whole in one answer; the rest are named.</summary>
    private const int NotesRead = 12;

    public static string GroupWord(NoteGroup group) => group.ToString().ToLowerInvariant();

    /// <summary>What the assistant is always told on a project's page: the rules and preferences in full, since it must keep to them
    /// without looking, and how much else there is to recall.</summary>
    public static string Steering(IReadOnlyList<ProjectNote> notes)
    {
        var held  = notes.Where(note => note.ReplacedBy is null).ToList();
        var parts = new List<string>();
        if (Listed(NoteGroup.Rule) is { Length: > 0 } rules) parts.Add("Rules the user has set for this project; keep to them:\n" + rules);
        if (Listed(NoteGroup.Preference) is { Length: > 0 } likes) parts.Add("How the user likes to work, in every project:\n" + likes);
        var rest = held.Where(note => !note.Steers).CountBy(note => note.Group).OrderBy(group => group.Key).Select(group => $"{group.Value} {GroupWord(group.Key)}").ToList();
        parts.Add(rest.Count == 0 ? "The project's memory holds nothing else yet; use remember for what later conversations should know."
                                  : $"The project's memory also holds: {string.Join(", ", rest)}. Use recall to read it, and remember to add to it.");
        return string.Join("\n\n", parts);

        string Listed(NoteGroup group) => string.Join("\n", held.Where(note => note.Group == group).Select(note => $"- {note.Title}: {note.Text.Trim()}"));
    }

    /// <summary>What <c>recall</c> answers when nothing is asked for: every note by its title, in its group and topic.</summary>
    public static string MemoryOutline(IReadOnlyList<ProjectNote> notes, NoteGroup? only)
    {
        var held = notes.Where(note => note.ReplacedBy is null && (only is null || note.Group == only)).ToList();
        if (held.Count == 0) return only is null ? "The project's memory is empty." : $"The project's memory has no {GroupWord(only.Value)} notes.";
        return string.Join("\n\n", held.GroupBy(note => note.Group).OrderBy(group => group.Key).Select(group =>
            $"## {group.Key} ({group.Count()})\n" + string.Join("\n", group.OrderBy(note => note.Topic).ThenBy(note => note.Title)
                .Select(note => "- " + (note.Topic.Length == 0 ? string.Empty : $"{note.Topic} / ") + note.Title))))
            + (only is null ? "\n\nWhat has been done is in read_project_history." : string.Empty);
    }

    /// <summary>What <c>recall</c> answers for <paramref name="query"/>: the notes that hold every word of it, or where none does, those that
    /// hold the most of them.</summary>
    public static string Recalled(ProjectGraph graph, IReadOnlyList<ProjectNote> notes, string query, NoteGroup? only)
    {
        var words = query.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var found = notes.Where(note => note.ReplacedBy is null && (only is null || note.Group == only))
            .Select(note => (Note: note, Hits: words.Count(word => $"{note.Title}\n{note.Topic}\n{note.Text}".Contains(word, StringComparison.OrdinalIgnoreCase))))
            .Where(one => one.Hits > 0).OrderByDescending(one => one.Hits).ToList();
        if (found.Any(one => one.Hits == words.Length)) found = [.. found.Where(one => one.Hits == words.Length)];
        return found.Count == 0 ? $"Nothing in the project's memory mentions '{query}'. Call recall with no arguments for an outline."
                                : NotesReadOut(graph, notes, [.. found.Select(one => one.Note)]);
    }

    /// <summary>What <c>recall</c> answers for something: the notes linked to it, and what else is.</summary>
    public static string Around(ProjectGraph graph, string id, IReadOnlyList<ProjectNote> notes, NoteGroup? only)
    {
        var near    = graph.Around(id, 1).Where(found => found.Node.Type is not (ProjectGraph.GroupType or ProjectGraph.TopicType)).Select(found => found.Node).ToList();
        var ids     = near.Select(node => node.Id).Append(id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var linked  = notes.Where(note => ids.Contains(ProjectGraph.IdOf(note)) && (only is null || note.Group == only)).ToList();
        var others  = near.Where(node => node.Type != ProjectGraph.NoteType).Select(node => $"- {node.Type} '{node.Label}' ({node.Id})").ToList();
        if (linked.Count == 0 && others.Count == 0) return $"Nothing is linked to '{graph.Find(id)?.Label ?? id}'.";
        return string.Join("\n\n", new[]
        {
            linked.Count == 0 ? null : NotesReadOut(graph, notes, linked),
            others.Count == 0 ? null : "Also linked:\n" + string.Join("\n", others),
        }.OfType<string>());
    }

    private static string NotesReadOut(ProjectGraph graph, IReadOnlyList<ProjectNote> all, IReadOnlyList<ProjectNote> found)
    {
        var whole = string.Join("\n\n", found.Take(NotesRead).Select(note =>
        {
            var about    = note.About.Select(graph.Find).Where(node => node is not null).Select(node => $"{node!.Type} '{node.Label}'").ToList();
            var replaced = all.Where(old => old.ReplacedBy == note.Id).Select(old => $"'{old.Title}'").ToList();
            return $"### [{GroupWord(note.Group)}] {note.Title}\n**ID:** {note.Id}"
                 + (note.Topic.Length == 0 ? string.Empty : $"\n**Topic:** {note.Topic}")
                 + $"\n**Written:** {ProjectTimes.Shown(note.Changed)} by the {(note.By == ProjectActor.Agent ? "agent" : "user")}"
                 + (about.Count == 0 ? string.Empty : $"\n**About:** {string.Join(", ", about)}")
                 + (replaced.Count == 0 ? string.Empty : $"\n**Replaces:** {string.Join(", ", replaced)}")
                 + (note.ReplacedBy is null ? string.Empty : "\n**No longer holds:** it has been replaced.")
                 + $"\n\n{note.Text}";
        }));
        return found.Count <= NotesRead ? whole
            : whole + $"\n\nAnd {found.Count - NotesRead} more: {string.Join("; ", found.Skip(NotesRead).Select(note => note.Title))}. Narrow the query to read them.";
    }

    private static string Change(ProjectActivityEntry entry, ProjectsConfig config) => entry.Kind switch
    {
        ProjectChangeKind.ProjectUpgraded => "upgraded the project to the current format",
        ProjectChangeKind.DetailsEdited   => "edited the project's name or description",
        ProjectChangeKind.CriteriaChanged => "changed the completion criteria",
        ProjectChangeKind.ItemAdded       => $"added '{entry.Title}'",
        ProjectChangeKind.ItemEdited      => $"edited '{entry.Title}'",
        ProjectChangeKind.ItemStatusSet   => $"moved '{entry.Title}' from {config.Resolve(entry.From ?? string.Empty).Label} to {config.Resolve(entry.To ?? string.Empty).Label}",
        ProjectChangeKind.ItemMoved       => $"changed where '{entry.Title}' stands in the backlog",
        ProjectChangeKind.ItemAssigned    => $"assigned '{entry.Title}' to {AssigneeWord(ProjectStore.AssigneeNamed(entry.To))}",
        ProjectChangeKind.ItemWaitingOn   => entry.To is null ? $"'{entry.Title}' no longer waits on anything" : $"'{entry.Title}' waits on {entry.To}",
        ProjectChangeKind.NoteAdded       => $"noted '{entry.Title}'",
        ProjectChangeKind.NoteEdited      => $"edited the note '{entry.Title}'",
        ProjectChangeKind.NoteReplaced    => $"replaced the note '{entry.From}' with '{entry.Title}'",
        ProjectChangeKind.NoteDeleted     => $"deleted the note '{entry.Title}'",
        ProjectChangeKind.PlanAdded       => $"wrote the plan '{entry.Title}'",
        ProjectChangeKind.PlanEdited      => $"edited the plan '{entry.Title}'",
        ProjectChangeKind.PlanAgreed      => $"agreed the plan '{entry.Title}'",
        ProjectChangeKind.PlanDeleted     => $"deleted the plan '{entry.Title}'",
        ProjectChangeKind.TaskAdded       => $"wrote the task '{entry.Title}'",
        ProjectChangeKind.TaskEdited      => $"edited the task '{entry.Title}'",
        ProjectChangeKind.TaskDeleted     => $"deleted the task '{entry.Title}'",
        ProjectChangeKind.TaskStarted     => $"started the task '{entry.Title}'",
        ProjectChangeKind.TaskEnded       => $"ended the task '{entry.Title}' ({entry.To})",
        _                                 => $"deleted '{entry.Title}'",
    };

    /// <summary>A backlog item a search found: its id is the one <c>read_backlog_item</c> already speaks.</summary>
    public static SearchHit BacklogHit(Guid id, string title, string statusLabel, string description) =>
        new(id.ToString(), title, $"[{statusLabel}] {Truncate(description, 120)}");

    private static string PreviewTail(ProjectSummary project) =>
        string.IsNullOrWhiteSpace(project.DescriptionPreview) ? string.Empty : $" — {project.DescriptionPreview}";

    /// <summary><paramref name="text"/> on one line, cut to <paramref name="max"/> characters with an ellipsis.</summary>
    private static string Truncate(string text, int max)
    {
        var flat = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length <= max ? flat : flat[..max].TrimEnd() + "…";
    }
}
