using System;

namespace Nexaflow.Features.Projects.Model;

/// <summary>Who a backlog item is for: a project is one person's, so it is theirs, the assistant's, or not yet anyone's.</summary>
public enum BacklogAssignee
{
    Nobody,
    Me,
    Agent,
}

/// <summary>
/// One backlog item. <see cref="StatusKey"/> references a configured <see cref="BacklogStatusDef.Key"/>
/// by NAME (never an index), so reordering the workspace's statuses never moves an item and deleting a
/// status leaves the item flagged invalid rather than silently remapped. <see cref="Description"/> is
/// markdown.
/// </summary>
public class BacklogItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;

    /// <summary>Markdown.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>The configured status this item is in, by <see cref="BacklogStatusDef.Key"/>.</summary>
    public string StatusKey { get; set; } = "NotStarted";

    /// <summary>Where the item stands in the backlog: lower is worked on sooner. Only the order means anything.</summary>
    public long Rank { get; set; }

    /// <summary>Who is to do it.</summary>
    public BacklogAssignee Assignee { get; set; }

    /// <summary>Who or what the item is held up by, in the person's own words; empty when nothing holds it up.</summary>
    public string WaitingOn { get; set; } = string.Empty;

    /// <summary>The plan it was a step of, or null for one added by itself.</summary>
    public Guid? Plan { get; set; }

    /// <summary>When it was added, in UTC. Null for an item from before that was kept.</summary>
    public DateTime? Created { get; set; }

    /// <summary>When anything but its place in the order last changed, in UTC.</summary>
    public DateTime? Changed { get; set; }

    /// <summary>When it reached the end of the statuses or was cancelled, in UTC. Null while it is open.</summary>
    public DateTime? Closed { get; set; }
}
