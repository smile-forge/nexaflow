using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Features.Projects.ClientTools;

/// <summary>
/// What the person does on a project's page: write its header, keep its completion criteria, and work its backlog - add, edit, move
/// through the statuses and delete items - and bring an old project's file up to date. Each leaves the page as the page's own
/// controls do. They change the project's files, so each asks first, as a file-system delete does.
/// </summary>
internal static class ProjectDetailTools
{
    public static IReadOnlyList<IClientTool> For(ProjectDetailViewModel vm) =>
    [
        new DelegateClientTool(
            "add_backlog_item",
            "Add an item to the end of the project's backlog, as the New item box and Add button do, and select it. Its status is the first one.",
            [
                new ClientToolParameter("title", "The item's title."),
                new ClientToolParameter("description", "The item's markdown detail. Optional.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                var title = ToolArgs.Str(args, "title", "name");
                if (string.IsNullOrWhiteSpace(title)) return ToolResult.Error("No 'title' provided.");
                var before = vm.Backlog.Count;
                vm.NewTodoTitle = title;
                vm.AddTodoCommand.Execute(null);
                if (vm.Backlog.Count == before || vm.SelectedItem is not { } added) return ToolResult.Error("The item was not added: the project's file could not be written.");
                if (ToolArgs.Str(args, "description", "detail") is { } detail)
                {
                    added.Description = detail;
                    vm.SaveBacklogItem(added);
                }
                return ToolResult.Ok($"added '{added.Title}'", $"Added backlog item [{added.Id}] '{added.Title}' ({added.StatusLabel}).");
            })),

        new DelegateClientTool(
            "edit_backlog_item",
            "Change a backlog item's title and/or markdown detail and save it, as editing the item and pressing its Save button does. " +
            "Identify the item by title or id; defaults to the selected item.",
            [
                new ClientToolParameter("item", "Backlog item title or id. Optional - defaults to the selected item.", Required: false),
                new ClientToolParameter("title", "The new title. Optional.", Required: false),
                new ClientToolParameter("description", "The new markdown detail, replacing the old. Optional.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                if (ItemNamed(vm, args) is not { } item) return NoItem(vm, args);
                var title = ToolArgs.Str(args, "title", "name");
                var detail = ToolArgs.Raw(args, "description", "detail");
                if (title is null && detail is null) return ToolResult.Error("Nothing to change: give a 'title' or a 'description'.");
                if (title is not null && string.IsNullOrWhiteSpace(title)) return ToolResult.Error("'title' cannot be empty.");
                vm.SelectedItem = item;
                if (title is not null) item.Title = title;
                if (detail is not null) item.Description = detail;
                vm.SaveItemCommand.Execute(null);
                return item.HasUnsavedChanges
                    ? ToolResult.Error("The item was not saved: the project's file could not be written.")
                    : ToolResult.Ok($"saved '{item.Title}'", $"Saved backlog item [{item.Id}] '{item.Title}'.");
            })),

        new DelegateClientTool(
            "set_backlog_item_status",
            "Set a backlog item to any of the workspace's statuses, as the item's status box does. Identify the item by title or id; defaults to the " +
            "selected item. The status is its key or its label, e.g. \"AwaitingDesign\" or \"Awaiting Design\".",
            [
                new ClientToolParameter("item", "Backlog item title or id. Optional - defaults to the selected item.", Required: false),
                new ClientToolParameter("status", "The status's key or label."),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                if (ItemNamed(vm, args) is not { } item) return NoItem(vm, args);
                var named = ToolArgs.Str(args, "status", "state");
                var status = vm.Config.BacklogStatuses.FirstOrDefault(s => string.Equals(s.Key, named, StringComparison.OrdinalIgnoreCase)
                                                                       || string.Equals(s.Label, named, StringComparison.OrdinalIgnoreCase));
                if (status is null)
                    return ToolResult.Error($"No status '{named}'. The statuses are: {string.Join(", ", vm.Config.BacklogStatuses.Select(s => $"{s.Label} ({s.Key})"))}.");
                vm.SelectedItem = item;
                item.StatusKey = status.Key;
                return ToolResult.Ok($"'{item.Title}' is {item.StatusLabel}", $"Backlog item [{item.Id}] '{item.Title}' is now {item.StatusLabel}.");
            })),

        new DelegateClientTool(
            "progress_backlog_item",
            "Step a backlog item forward to the next status in the workflow, as its Progress button does. Identify the item by title or id; " +
            "defaults to the selected item.",
            [ new ClientToolParameter("item", "Backlog item title or id. Optional - defaults to the selected item.", Required: false) ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                if (ItemNamed(vm, args) is not { } item) return NoItem(vm, args);
                if (!item.ProgressCommand.CanExecute(null))
                    return ToolResult.Error($"'{item.Title}' is {item.StatusLabel}, which has no next status.");
                var from = item.StatusLabel;
                item.ProgressCommand.Execute(null);
                return ToolResult.Ok($"'{item.Title}' is {item.StatusLabel}", $"Backlog item [{item.Id}] '{item.Title}' went from {from} to {item.StatusLabel}.");
            })),

        new DelegateClientTool(
            "delete_backlog_item",
            "Delete a backlog item from the project, as its Delete button does once confirmed. Identify the item by title or id; defaults to the " +
            "selected item.",
            [ new ClientToolParameter("item", "Backlog item title or id. Optional - defaults to the selected item.", Required: false) ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                if (ItemNamed(vm, args) is not { } item) return NoItem(vm, args);
                var title = item.Title;
                return vm.DeleteBacklogItem(item)
                    ? ToolResult.Ok($"deleted '{title}'", $"Deleted backlog item '{title}'.")
                    : ToolResult.Error("The item was not deleted: the project's file could not be written.");
            })),

        new DelegateClientTool(
            "add_completion_criterion",
            "Add a completion criterion to the project, as the Add button of the criteria list does.",
            [
                new ClientToolParameter("text", "The acceptance statement."),
                new ClientToolParameter("status", "should, shouldnt, done or faulted. Optional - defaults to should.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                var text = ToolArgs.Str(args, "text", "criterion");
                if (string.IsNullOrWhiteSpace(text)) return ToolResult.Error("No 'text' provided.");
                if (StatusNamed(args) is not { } status) return BadStatus();
                var before = vm.CompletionCriteria.Count;
                vm.AddCriterionCommand.Execute(null);
                if (vm.CompletionCriteria.Count == before) return ToolResult.Error("The criterion was not added: the project's file could not be written.");
                var added = vm.CompletionCriteria[^1];
                added.Text = text;
                added.Status = status;
                return ToolResult.Ok($"added criterion {vm.CompletionCriteria.Count}", $"Added criterion {vm.CompletionCriteria.Count} [{added.Status}] {added.Text}");
            })),

        new DelegateClientTool(
            "edit_completion_criterion",
            "Change a completion criterion's statement and/or status, as the criteria list's own boxes do. Identify it by its number (1 is the " +
            "first, as read_project lists them) or by its text.",
            [
                new ClientToolParameter("criterion", "The criterion's number, or its text (or the start of it)."),
                new ClientToolParameter("text", "The new statement. Optional.", Required: false),
                new ClientToolParameter("status", "should, shouldnt, done or faulted. Optional.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                if (CriterionNamed(vm, args) is not { } criterion) return NoCriterion(vm, args);
                var text = ToolArgs.Str(args, "text", "new_text");
                if (text is null && ToolArgs.Str(args, "status", "state") is null) return ToolResult.Error("Nothing to change: give a 'text' or a 'status'.");
                if (StatusNamed(args) is not { } status) return BadStatus();
                if (text is not null) criterion.Text = text;
                if (ToolArgs.Str(args, "status", "state") is not null) criterion.Status = status;
                return ToolResult.Ok($"criterion {vm.CompletionCriteria.IndexOf(criterion) + 1}", $"Criterion {vm.CompletionCriteria.IndexOf(criterion) + 1} is now [{criterion.Status}] {criterion.Text}");
            })),

        new DelegateClientTool(
            "remove_completion_criterion",
            "Remove a completion criterion from the project, as its remove button does. Identify it by its number (1 is the first) or by its text.",
            [ new ClientToolParameter("criterion", "The criterion's number, or its text (or the start of it).") ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                if (CriterionNamed(vm, args) is not { } criterion) return NoCriterion(vm, args);
                var said = criterion.Text;
                vm.RemoveCriterionCommand.Execute(criterion);
                return vm.CompletionCriteria.Contains(criterion)
                    ? ToolResult.Error("The criterion was not removed: the project's file could not be written.")
                    : ToolResult.Ok("criterion removed", $"Removed the criterion '{said}'.");
            })),

        new DelegateClientTool(
            "edit_project_details",
            "Change the project's name and/or its markdown description, as the Project Details tab's boxes do. Saved with the project.",
            [
                new ClientToolParameter("name", "The project's new display name. Optional.", Required: false),
                new ClientToolParameter("description", "The new markdown description, replacing the old. Optional.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (Unwritable(vm) is { } why) return why;
                var name = ToolArgs.Str(args, "name", "title");
                var description = ToolArgs.Raw(args, "description", "detail");
                if (name is null && description is null) return ToolResult.Error("Nothing to change: give a 'name' or a 'description'.");
                if (name is not null && string.IsNullOrWhiteSpace(name)) return ToolResult.Error("'name' cannot be empty.");
                if (name is not null) vm.ProjectName = name;
                if (description is not null) vm.Description = description;
                return ToolResult.Ok($"saved '{vm.ProjectName}'", $"The project is now named '{vm.ProjectName}'.");
            })),

        new DelegateClientTool(
            "upgrade_project",
            "Bring a project saved by an older version up to the current file format, as the page's Upgrade button does. Until it is upgraded the " +
            "page is read-only.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) => vm.RunOnUiAsync(() =>
            {
                if (vm.IsUnreadable) return ToolResult.Error($"The project's file cannot be read: {vm.ReadFailure}");
                if (!vm.NeedsUpgrade) return ToolResult.Ok("already current", "The project is already in the current format.");
                vm.UpgradeCommand.Execute(null);
                return vm.NeedsUpgrade
                    ? ToolResult.Error("The project was not upgraded: its file could not be written.")
                    : ToolResult.Ok("upgraded", "The project is in the current format and can be edited.");
            })),
    ];

    /// <summary>Why the page cannot be written to, or null when it can: it is read-only until upgraded, and while its file cannot be read.</summary>
    private static ToolResult? Unwritable(ProjectDetailViewModel vm) =>
        vm.IsUnreadable ? ToolResult.Error($"The project's file cannot be read: {vm.ReadFailure}")
        : vm.IsReadOnly ? ToolResult.Error("The project is in an older format and read-only until it is upgraded (upgrade_project).")
        : null;

    private static BacklogItemViewModel? ItemNamed(ProjectDetailViewModel vm, System.Text.Json.Nodes.JsonObject args)
    {
        var key = ToolArgs.Str(args, "item", "id");
        return key is null
            ? vm.SelectedItem
            : vm.Backlog.FirstOrDefault(b => string.Equals(b.Id.ToString(), key, StringComparison.OrdinalIgnoreCase)
                                          || string.Equals(b.Title, key, StringComparison.OrdinalIgnoreCase));
    }

    private static ToolResult NoItem(ProjectDetailViewModel vm, System.Text.Json.Nodes.JsonObject args) =>
        ToolResult.Error(ToolArgs.Str(args, "item", "id") is { } key ? $"No backlog item matching '{key}'." : "No backlog item is selected.");

    private static CompletionCriterionViewModel? CriterionNamed(ProjectDetailViewModel vm, System.Text.Json.Nodes.JsonObject args)
    {
        var key = ToolArgs.Str(args, "criterion", "number", "index");
        if (key is null) return null;
        if (int.TryParse(key, out var number)) return number >= 1 && number <= vm.CompletionCriteria.Count ? vm.CompletionCriteria[number - 1] : null;
        return vm.CompletionCriteria.FirstOrDefault(c => string.Equals(c.Text, key, StringComparison.OrdinalIgnoreCase))
            ?? vm.CompletionCriteria.FirstOrDefault(c => c.Text.StartsWith(key, StringComparison.OrdinalIgnoreCase));
    }

    private static ToolResult NoCriterion(ProjectDetailViewModel vm, System.Text.Json.Nodes.JsonObject args) =>
        ToolResult.Error($"No completion criterion matching '{ToolArgs.Str(args, "criterion", "number", "index")}'; the project has {vm.CompletionCriteria.Count}.");

    /// <summary>The status the call names: <see cref="CompletionStatus.Should"/> when it names none, null when it names one there is not.</summary>
    private static CompletionStatus? StatusNamed(System.Text.Json.Nodes.JsonObject args) =>
        ToolArgs.Str(args, "status", "state")?.Replace("'", "").Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant() switch
        {
            null                  => CompletionStatus.Should,
            "should"              => CompletionStatus.Should,
            "shouldnt" or "shouldnot" => CompletionStatus.Shouldnt,
            "done"                => CompletionStatus.Done,
            "faulted" or "fault"  => CompletionStatus.Faulted,
            _                     => null,
        };

    private static ToolResult BadStatus() => ToolResult.Error("'status' must be should, shouldnt, done or faulted.");
}
