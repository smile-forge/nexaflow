using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Features.Projects.ClientTools;

/// <summary>The project's tasks as the assistant uses them: read, with what their runs came to, and written for the person to start.
/// Starting one, answering it and looking it over are the person's, on the page.</summary>
internal static class AgentTaskTools
{
    public static IReadOnlyList<IClientTool> For(ProjectDetailViewModel vm) =>
    [
        new DelegateClientTool(
            "read_tasks",
            "Read the project's tasks - work the user hands you to do by yourself - and how their last runs went. Name one to read what it says and its last report.",
            [ new ClientToolParameter("task", "The task's title or id. Optional - lists them all without it.", Required: false) ],
            ToolSafety.SafeOperation,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (vm.IsUnreadable) return Unreadable(vm);
                vm.Tasks.Refresh();
                if (ToolArgs.Str(args, "task", "title", "id") is not { } key)
                    return ToolResult.Ok("the project's tasks", ProjectReadouts.Tasks([.. vm.Tasks.Rows.Where(row => !row.IsNew).Select(row => (row.Saved, LastRun(vm, row.Id)))]));
                return TaskNamed(vm, key) is { } named
                    ? ToolResult.Ok($"read '{named.Saved.Title}'", ProjectReadouts.Task(named.Saved, LastRun(vm, named.Id)))
                    : ToolResult.Error($"No task matching '{key}'.");
            })),

        new DelegateClientTool(
            "write_task",
            "Write a task for you to do later by yourself, or rewrite one. The user looks it over and starts it on the project's Tasks tab. Say in 'text' all " +
            "you will need to know: you will have the project and its memory, and nothing of this conversation.",
            [
                new ClientToolParameter("title", "A short title."),
                new ClientToolParameter("text", "What to do, in markdown, and how to tell it is done."),
                new ClientToolParameter("may", "What it may do without asking, separated by commas: backlog (add and change items and criteria), plans (write drafts), files (create, change, copy, move and rename files). Optional - nothing without it. Name only what the task needs.", Required: false),
                new ClientToolParameter("minutes", "How long it may work. Optional - defaults to 30.", Required: false),
                new ClientToolParameter("steps", "How many steps it may take. Optional - defaults to 60.", Required: false),
                new ClientToolParameter("item", "The backlog item it carries out, by title or id. Optional.", Required: false),
                new ClientToolParameter("task", "The title or id of the task to rewrite. Optional - a new one without it.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (vm.IsUnreadable) return Unreadable(vm);
                if (vm.IsReadOnly) return ToolResult.Error("The project is in an older format and read-only until it is upgraded (upgrade_project).");
                if (ToolArgs.Str(args, "title") is not { } title || string.IsNullOrWhiteSpace(title)) return ToolResult.Error("No 'title' provided.");
                if (ToolArgs.Raw(args, "text", "instructions") is not { } text || string.IsNullOrWhiteSpace(text)) return ToolResult.Error("No 'text' provided.");

                var may = new HashSet<TaskPermission>();
                foreach (var word in (ToolArgs.Str(args, "may") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (Enum.TryParse<TaskPermission>(word, ignoreCase: true, out var one) && Enum.IsDefined(one)) may.Add(one);
                    else return ToolResult.Error($"'may' takes backlog, plans and files, not '{word}'.");
                if (Limit("minutes", AgentTask.UsualMinutes) is not { } minutes || Limit("steps", AgentTask.UsualSteps) is not { } steps)
                    return ToolResult.Error("'minutes' and 'steps' must be whole numbers, 1 or more.");

                vm.Tasks.Refresh();
                var task = new AgentTask { Title = title.Trim(), Text = text, May = may, Minutes = minutes, Steps = steps };
                if (ToolArgs.Str(args, "task") is { } rewritten)
                {
                    if (TaskNamed(vm, rewritten) is not { } old) return ToolResult.Error($"No task matching '{rewritten}'.");
                    if (old.HasUnsavedChanges) return ToolResult.Error($"The user is editing '{old.Saved.Title}' and has not saved it. Ask them to save it first.");
                    (task.Id, task.Item) = (old.Id, old.Saved.Item);
                }
                if (ToolArgs.Str(args, "item") is { } carried)
                {
                    if (vm.Backlog.FirstOrDefault(row => string.Equals(row.Id.ToString(), carried, StringComparison.OrdinalIgnoreCase)
                                                      || string.Equals(row.Title, carried, StringComparison.OrdinalIgnoreCase)) is not { } item)
                        return ToolResult.Error($"No backlog item matching '{carried}'.");
                    task.Item = item.Id;
                }

                if (!vm.TrySave(() => vm.Tasks.Tasks.Save(task))) return ToolResult.Error("The task was not saved: the project's files could not be written.");
                vm.Tasks.Refresh();
                vm.Tasks.ShowTask(task.Id);
                return ToolResult.Ok($"wrote the task '{task.Title}'", $"Wrote the task [{task.Id}] '{task.Title}'. The user starts it on the project's Tasks tab.");

                int? Limit(string name, int usual) => ToolArgs.Str(args, name) is not { } given ? usual : int.TryParse(given, out var limit) && limit > 0 ? limit : null;
            })),
    ];

    private static AgentTaskViewModel? TaskNamed(ProjectDetailViewModel vm, string key) => vm.Tasks.Rows.FirstOrDefault(row => !row.IsNew
        && (string.Equals(row.Id.ToString(), key, StringComparison.OrdinalIgnoreCase) || string.Equals(row.Saved.Title, key, StringComparison.OrdinalIgnoreCase)));

    private static AgentTaskRun? LastRun(ProjectDetailViewModel vm, Guid task) => vm.Tasks.AllRuns.FirstOrDefault(run => run.Task == task);

    private static ToolResult Unreadable(ProjectDetailViewModel vm) => ToolResult.Error($"The project's file cannot be read: {vm.ReadFailure}");
}
