namespace Nexaflow.Features.Projects.Model;

/// <summary>Something a task may do without asking, of what the assistant otherwise asks first. Kept in a task's file by name, so a
/// name here is never changed.</summary>
public enum TaskPermission
{
    /// <summary>Add and change backlog items and completion criteria.</summary>
    Backlog,

    /// <summary>Write draft plans. Agreeing one stays the person's.</summary>
    Plans,

    /// <summary>Create, change, copy, move and rename files in the project's folder.</summary>
    Files,
}

/// <summary>Work for the assistant to do by itself: what to do, what it may do without asking, and how much it may take.</summary>
public sealed class AgentTask
{
    public const int UsualMinutes = 30;
    public const int UsualSteps   = 60;

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;

    /// <summary>What to do, in markdown.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>The backlog item it is about, or null.</summary>
    public Guid? Item { get; set; }

    /// <summary>What it may do without asking.</summary>
    public IReadOnlySet<TaskPermission> May { get; set; } = new HashSet<TaskPermission>();

    /// <summary>How long it may work, in minutes. Time it waits for an answer does not count.</summary>
    public int Minutes { get; set; } = UsualMinutes;

    /// <summary>How many steps it may take.</summary>
    public int Steps { get; set; } = UsualSteps;

    public ProjectActor By { get; set; }
    public DateTime? Created { get; set; }
    public DateTime? Changed { get; set; }
}

/// <summary>
/// What a task may do without asking, as the tools that do it. Whatever asks first and is not named here is asked of the person,
/// always: deleting anything, setting a rule, opening a page, running a file's action.
/// </summary>
public static class TaskMandate
{
    private static readonly Dictionary<string, TaskPermission> _needs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["add_backlog_item"]          = TaskPermission.Backlog,
        ["edit_backlog_item"]         = TaskPermission.Backlog,
        ["set_backlog_item_status"]   = TaskPermission.Backlog,
        ["progress_backlog_item"]     = TaskPermission.Backlog,
        ["add_completion_criterion"]  = TaskPermission.Backlog,
        ["edit_completion_criterion"] = TaskPermission.Backlog,
        ["write_plan"]                = TaskPermission.Plans,
        ["create_text_file"]          = TaskPermission.Files,
        ["create_directory"]          = TaskPermission.Files,
        ["copy_file"]                 = TaskPermission.Files,
        ["move_file"]                 = TaskPermission.Files,
        ["rename_file"]               = TaskPermission.Files,
        ["use_file_tool"]             = TaskPermission.Files,
        ["save_edits"]                = TaskPermission.Files,
    };

    /// <summary>Whether a task given <paramref name="may"/> can call <paramref name="tool"/>, which asks first, without asking.</summary>
    public static bool Covers(IReadOnlySet<TaskPermission> may, string tool) => _needs.TryGetValue(tool, out var needed) && may.Contains(needed);
}
