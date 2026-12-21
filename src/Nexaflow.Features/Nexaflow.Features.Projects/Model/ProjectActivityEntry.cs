namespace Nexaflow.Features.Projects.Model;

/// <summary>Who made a change to a project: the person whose project it is, or the assistant working in it.</summary>
public enum ProjectActor
{
    Person,
    Agent,
}

/// <summary>What a change to a project was. Kept in its history by name, so a name here is never changed.</summary>
public enum ProjectChangeKind
{
    ProjectUpgraded,
    DetailsEdited,
    CriteriaChanged,
    ItemAdded,
    ItemEdited,
    ItemStatusSet,
    ItemMoved,
    ItemAssigned,
    ItemWaitingOn,
    ItemDeleted,
}

/// <summary>One line of a project's history: what changed, when, and who changed it.</summary>
/// <param name="At">When, in UTC.</param>
/// <param name="Item">The backlog item changed, or null for a change to the project itself.</param>
/// <param name="Title">That item's title as it stood, so the line still reads once the item is renamed or deleted.</param>
/// <param name="From">What it was before, where that is a word: a status's key, an assignee.</param>
/// <param name="To">What it is now: a status's key, an assignee, what is waited on.</param>
public sealed record ProjectActivityEntry(
    DateTime At, ProjectActor By, ProjectChangeKind Kind, Guid? Item = null, string? Title = null, string? From = null, string? To = null);
