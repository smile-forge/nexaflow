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
}
