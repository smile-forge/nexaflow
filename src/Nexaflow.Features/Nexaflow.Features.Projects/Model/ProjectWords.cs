using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.Model;

/// <summary>A project's values as the page says them, in the user's language. What the assistant reads is <see cref="ProjectReadouts"/>.</summary>
public static class ProjectWords
{
    public static string Assignee(BacklogAssignee assignee) => assignee switch
    {
        BacklogAssignee.Me    => Str.Get("Projects.Assignee.Me"),
        BacklogAssignee.Agent => Str.Get("Projects.Assignee.Agent"),
        _                     => Str.Get("Projects.Assignee.Nobody"),
    };

    /// <summary>Who an item is for and what holds it up, for its row; empty when it is nobody's and nothing does.</summary>
    public static string RowNote(BacklogAssignee assignee, string waitingOn) => string.Join("  ·  ", new[]
    {
        assignee == BacklogAssignee.Nobody ? null : Assignee(assignee),
        waitingOn.Length == 0 ? null : Str.Format("Projects.Detail.WaitingOnFormat", waitingOn),
    }.OfType<string>());

    public static string Actor(ProjectActor actor) =>
        actor == ProjectActor.Agent ? Str.Get("Projects.Assignee.Agent") : Str.Get("Projects.Actor.You");

    /// <summary>What a change was, as a line of the overview.</summary>
    public static string Change(ProjectActivityEntry entry, ProjectsConfig config) => entry.Kind switch
    {
        ProjectChangeKind.ProjectUpgraded => Str.Get("Projects.Change.Upgraded"),
        ProjectChangeKind.DetailsEdited   => Str.Get("Projects.Change.Details"),
        ProjectChangeKind.CriteriaChanged => Str.Get("Projects.Change.Criteria"),
        ProjectChangeKind.ItemAdded       => Str.Format("Projects.Change.AddedFormat", entry.Title),
        ProjectChangeKind.ItemEdited      => Str.Format("Projects.Change.EditedFormat", entry.Title),
        ProjectChangeKind.ItemStatusSet   => Str.Format("Projects.Change.StatusFormat", entry.Title, config.Resolve(entry.To ?? string.Empty).Label),
        ProjectChangeKind.ItemMoved       => Str.Format("Projects.Change.MovedFormat", entry.Title),
        ProjectChangeKind.ItemAssigned    => Str.Format("Projects.Change.AssignedFormat", entry.Title, Assignee(ProjectStore.AssigneeNamed(entry.To))),
        ProjectChangeKind.ItemWaitingOn   => entry.To is null ? Str.Format("Projects.Change.NotWaitingFormat", entry.Title)
                                                              : Str.Format("Projects.Change.WaitingFormat", entry.Title, entry.To),
        _                                 => Str.Format("Projects.Change.DeletedFormat", entry.Title),
    };
}
