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
        ProjectChangeKind.NoteAdded       => Str.Format("Projects.Change.NoteAddedFormat", entry.Title),
        ProjectChangeKind.NoteEdited      => Str.Format("Projects.Change.NoteEditedFormat", entry.Title),
        ProjectChangeKind.NoteReplaced    => Str.Format("Projects.Change.NoteReplacedFormat", entry.Title, entry.From),
        ProjectChangeKind.NoteDeleted     => Str.Format("Projects.Change.NoteDeletedFormat", entry.Title),
        ProjectChangeKind.PlanAdded       => Str.Format("Projects.Change.PlanAddedFormat", entry.Title),
        ProjectChangeKind.PlanEdited      => Str.Format("Projects.Change.PlanEditedFormat", entry.Title),
        ProjectChangeKind.PlanAgreed      => Str.Format("Projects.Change.PlanAgreedFormat", entry.Title),
        ProjectChangeKind.PlanDeleted     => Str.Format("Projects.Change.PlanDeletedFormat", entry.Title),
        ProjectChangeKind.TaskAdded       => Str.Format("Projects.Change.TaskAddedFormat", entry.Title),
        ProjectChangeKind.TaskEdited      => Str.Format("Projects.Change.TaskEditedFormat", entry.Title),
        ProjectChangeKind.TaskDeleted     => Str.Format("Projects.Change.TaskDeletedFormat", entry.Title),
        ProjectChangeKind.TaskStarted     => Str.Format("Projects.Change.TaskStartedFormat", entry.Title),
        ProjectChangeKind.TaskEnded       => Str.Format("Projects.Change.TaskEndedFormat", entry.Title,
                                                 Enum.TryParse<TaskRunState>(entry.To, out var ended) ? State(ended) : entry.To),
        _                                 => Str.Format("Projects.Change.DeletedFormat", entry.Title),
    };

    public static string Group(NoteGroup group) => group switch
    {
        NoteGroup.Rule       => Str.Get("Projects.Memory.Group.Rule"),
        NoteGroup.Decision   => Str.Get("Projects.Memory.Group.Decision"),
        NoteGroup.Background => Str.Get("Projects.Memory.Group.Background"),
        NoteGroup.Person     => Str.Get("Projects.Memory.Group.Person"),
        NoteGroup.Question   => Str.Get("Projects.Memory.Group.Question"),
        _                    => Str.Get("Projects.Memory.Group.Preference"),
    };

    /// <summary>What a note's row says under its title: its group and topic, who wrote it, and when it last changed.</summary>
    public static string NoteLine(ProjectNote note) => string.Join("  ·  ", new[]
    {
        Group(note.Group),
        note.Topic,
        note.ReplacedBy is null ? null : Str.Get("Projects.Memory.Replaced"),
        note.Changed is null ? null : Actor(note.By),
        note.Changed is null ? null : ProjectTimes.Shown(note.Changed),
    }.Where(part => !string.IsNullOrEmpty(part)));

    /// <summary>What sort of thing a note is linked to, from its type in the <see cref="ProjectGraph"/>.</summary>
    public static string RelatedKind(string type) => type switch
    {
        ProjectGraph.NoteType         => Str.Get("Projects.Memory.Kind.Note"),
        ProjectGraph.ItemType         => Str.Get("Projects.Memory.Kind.Item"),
        ProjectGraph.PlanType         => Str.Get("Projects.Memory.Kind.Plan"),
        ProjectGraph.ConversationType => Str.Get("Projects.Memory.Kind.Conversation"),
        _                             => Str.Get("Projects.Memory.Kind.File"),
    };

    public static string State(PlanState state) => state switch
    {
        PlanState.Draft    => Str.Get("Projects.Plans.State.Draft"),
        PlanState.Agreed   => Str.Get("Projects.Plans.State.Agreed"),
        PlanState.UnderWay => Str.Get("Projects.Plans.State.UnderWay"),
        _                  => Str.Get("Projects.Plans.State.Done"),
    };

    /// <summary>What a plan's row says under its title: where it stands, who wrote it, and when it last changed.</summary>
    public static string PlanLine(ProjectPlan plan, PlanState state) =>
        plan.Changed is null ? State(state) : string.Join("  ·  ", State(state), Actor(plan.By), ProjectTimes.Shown(plan.Changed));

    public static string State(TaskRunState state) => state switch
    {
        TaskRunState.Running      => Str.Get("Projects.Tasks.State.Running"),
        TaskRunState.Waiting      => Str.Get("Projects.Tasks.State.Waiting"),
        TaskRunState.Finished     => Str.Get("Projects.Tasks.State.Finished"),
        TaskRunState.Stopped      => Str.Get("Projects.Tasks.State.Stopped"),
        TaskRunState.LimitReached => Str.Get("Projects.Tasks.State.LimitReached"),
        TaskRunState.Failed       => Str.Get("Projects.Tasks.State.Failed"),
        _                         => Str.Get("Projects.Tasks.State.Interrupted"),
    };
}
