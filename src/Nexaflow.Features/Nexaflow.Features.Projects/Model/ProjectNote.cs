namespace Nexaflow.Features.Projects.Model;

/// <summary>What a note in a project's memory is. The groups are fixed, so a model always knows where a thing is filed; topics,
/// one level below, are its own to make. Kept in a note's file by name, so a name here is never changed.</summary>
public enum NoteGroup
{
    /// <summary>What work on the project must keep to. The person's to set.</summary>
    Rule,

    /// <summary>What was decided, and why.</summary>
    Decision,

    /// <summary>What is worth knowing of the project and its surroundings.</summary>
    Background,

    /// <summary>Somebody involved, who has no part in Nexaflow themself.</summary>
    Person,

    /// <summary>What nobody has settled yet.</summary>
    Question,

    /// <summary>How the person likes to work, in every project of the workspace. The person's to set, and kept with the workspace.</summary>
    Preference,
}

/// <summary>One thing a project's memory holds.</summary>
public sealed class ProjectNote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public NoteGroup Group { get; set; } = NoteGroup.Background;
    public string Title { get; set; } = string.Empty;

    /// <summary>What it is filed under within its group; empty when under nothing.</summary>
    public string Topic { get; set; } = string.Empty;

    /// <summary>Markdown.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>What it is about, each by its id in the <see cref="ProjectGraph"/>.</summary>
    public IReadOnlyList<string> About { get; set; } = [];

    /// <summary>Who wrote it.</summary>
    public ProjectActor By { get; set; }

    /// <summary>The conversation it was kept from, or null.</summary>
    public string? Conversation { get; set; }

    /// <summary>The note that stands in its place, or null while it holds. A replaced note is kept, so what was once thought can be read.</summary>
    public Guid? ReplacedBy { get; set; }

    public DateTime? Created { get; set; }
    public DateTime? Changed { get; set; }

    /// <summary>Whether it steers what the assistant does, which is the person's to decide.</summary>
    public bool Steers => IsSteering(Group);

    public static bool IsSteering(NoteGroup group) => group is NoteGroup.Rule or NoteGroup.Preference;
}
