using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Features.Projects.ClientTools;

/// <summary>The project's plans as the assistant uses them: read, and written as drafts. Agreeing one is the person's, on the page.</summary>
internal static class ProjectPlanTools
{
    public static IReadOnlyList<IClientTool> For(ProjectDetailViewModel vm) =>
    [
        new DelegateClientTool(
            "read_plan",
            "Read one of the project's plans in full, with where it stands and the backlog items it became. With no arguments, lists every plan.",
            [ new ClientToolParameter("plan", "The plan's title or id. Optional.", Required: false) ],
            ToolSafety.SafeOperation,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (vm.IsUnreadable) return Unreadable(vm);
                vm.Plans.Refresh();
                if (ToolArgs.Str(args, "plan", "title", "id") is not { } key) return ToolResult.Ok("the project's plans", ProjectReadouts.Plans(vm.PlanLines()));
                return PlanNamed(vm, key) is { } row
                    ? ToolResult.Ok($"read '{row.Saved.Title}'", ProjectReadouts.Plan(row.Saved, row.State, [.. vm.Backlog.Where(item => item.Plan == row.Id).Select(item => (item.Title, item.StatusLabel))]))
                    : ToolResult.Error($"No plan matching '{key}'.");
            })),

        new DelegateClientTool(
            "write_plan",
            "Save a plan worked out with the user as a draft in the project, or rewrite a draft. The user agrees it on the project's Plans tab, which turns each " +
            "step into a backlog item. Write each step as a task-list line that is not indented (- [ ] what to do), its detail indented beneath it.",
            [
                new ClientToolParameter("title", "The plan's title."),
                new ClientToolParameter("text", "The whole plan, in markdown: the aim, the approach, and the steps."),
                new ClientToolParameter("item", "The backlog item it plans, by title or id. Optional.", Required: false),
                new ClientToolParameter("plan", "The title or id of the draft to rewrite. Optional - a new plan without it.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnUiAsync(() =>
            {
                if (vm.IsUnreadable) return Unreadable(vm);
                if (vm.IsReadOnly) return ToolResult.Error("The project is in an older format and read-only until it is upgraded (upgrade_project).");
                if (ToolArgs.Str(args, "title") is not { } title || string.IsNullOrWhiteSpace(title)) return ToolResult.Error("No 'title' provided.");
                if (ToolArgs.Raw(args, "text", "content") is not { } text || string.IsNullOrWhiteSpace(text)) return ToolResult.Error("No 'text' provided.");

                vm.Plans.Refresh();
                var draft = new ProjectPlan { Title = title.Trim(), Text = text };
                if (ToolArgs.Str(args, "plan") is { } rewritten)
                {
                    if (PlanNamed(vm, rewritten) is not { } old) return ToolResult.Error($"No plan matching '{rewritten}'.");
                    if (!old.IsDraft) return ToolResult.Error($"'{old.Saved.Title}' has been agreed and its steps are in the backlog: change those, or write a new plan.");
                    if (old.HasUnsavedChanges) return ToolResult.Error($"The user is editing '{old.Saved.Title}' and has not saved it. Ask them to save it first.");
                    (draft.Id, draft.Item) = (old.Id, old.Saved.Item);
                }
                if (ToolArgs.Str(args, "item") is { } planned)
                {
                    var item = vm.Backlog.FirstOrDefault(row => string.Equals(row.Id.ToString(), planned, StringComparison.OrdinalIgnoreCase)
                                                             || string.Equals(row.Title, planned, StringComparison.OrdinalIgnoreCase));
                    if (item is null) return ToolResult.Error($"No backlog item matching '{planned}'.");
                    draft.Item = item.Id;
                }

                if (!vm.TrySave(() => vm.Plans.Plans.Save(draft))) return ToolResult.Error("The plan was not saved: the project's files could not be written.");
                vm.Plans.Refresh();
                vm.Plans.ShowPlan(draft.Id);
                var steps = ProjectPlan.StepsIn(text).Count;
                return ToolResult.Ok($"saved the plan '{draft.Title}'", $"Saved the draft plan [{draft.Id}] '{draft.Title}' with {steps} step(s)."
                    + (steps == 0 ? " It has no '- [ ]' lines, so agreeing it would add nothing to the backlog." : " The user can agree it on the project's Plans tab."));
            })),
    ];

    private static ProjectPlanViewModel? PlanNamed(ProjectDetailViewModel vm, string key) => vm.Plans.Rows.FirstOrDefault(row => !row.IsNew
        && (string.Equals(row.Id.ToString(), key, StringComparison.OrdinalIgnoreCase) || string.Equals(row.Saved.Title, key, StringComparison.OrdinalIgnoreCase)));

    private static ToolResult Unreadable(ProjectDetailViewModel vm) => ToolResult.Error($"The project's file cannot be read: {vm.ReadFailure}");
}
