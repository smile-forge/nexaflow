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
    public readonly record struct BacklogLine(string Title, string StatusLabel);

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
              + string.Join("; ", backlog.Take(ItemsNamed).Select(b => $"{Truncate(b.Title, 50)} [{b.StatusLabel}]"))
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
            yield return "**Assigned to:** " + (item.Assignee == BacklogAssignee.Agent ? "agent (you, the assistant)" : "me (the user)");
        if (item.WaitingOn.Length > 0) yield return $"**Waiting on:** {item.WaitingOn}";

        var dates = new[] { ("added", item.Created), ("last changed", item.Changed), ("closed", item.Closed) }
            .Where(date => date.Item2 is not null)
            .Select(date => $"{date.Item1} {ProjectTimes.Shown(date.Item2)}");
        if (string.Join(", ", dates) is { Length: > 0 } said) yield return $"**Dates:** {said}";
    }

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
