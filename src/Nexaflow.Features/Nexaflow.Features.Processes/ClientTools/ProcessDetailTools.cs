using System.Text;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Features.Processes.Services;
using Nexaflow.Features.Processes.ViewModels;

namespace Nexaflow.Features.Processes.ClientTools;

/// <summary>
/// What a process's page offers the assistant, over the one process it is about: read it again, end it, change its priority, and read
/// its open handles. What the person's buttons there do, and no other process is reachable from here.
/// </summary>
internal static class ProcessDetailTools
{
    private const int HandlesListed = 200;

    public static IReadOnlyList<IClientTool> For(ProcessDetailViewModel page) =>
    [
        new DelegateClientTool(
            "refresh_process",
            "Read this process again now, instead of waiting for the page's next tick, and answer what the page now says of it.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                await page.ReadAgainAsync();
                return ToolResult.Ok("read again", page.GetContext());
            }),

        new DelegateClientTool(
            "kill_this_process",
            "End the process this page is about. 'tree' also ends the processes it started. May ask the person for administrator rights.",
            [new ClientToolParameter("tree", "true to also end the processes it started.", Required: false, Type: "boolean")],
            ToolSafety.RequiresApproval,
            async (args, _) => Outcome(await page.KillByToolAsync(ToolArgs.Bool(args, "tree")))),

        new DelegateClientTool(
            "set_this_process_priority",
            "Change the priority of the process this page is about. May ask the person for administrator rights.",
            [new ClientToolParameter("priority", "Idle | BelowNormal | Normal | AboveNormal | High | RealTime.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var priority = ToolArgs.Str(args, "priority");
                return string.IsNullOrWhiteSpace(priority)
                    ? ToolResult.Error("No priority", "The 'priority' argument is required.")
                    : Outcome(await page.SetPriorityByToolAsync(priority));
            }),

        new DelegateClientTool(
            "load_handles",
            "Read the process's open handles, which Windows only gives to an elevated reader, so the person is asked to approve it. It also " +
            "fills in the modules and command line of a protected process. Answers the handles (first 200).",
            [],
            ToolSafety.RequiresApproval,
            async (_, _) =>
            {
                await page.LoadHandlesAsync();
                if (page.HandlesError is { Length: > 0 } error) return ToolResult.Error("handles not read", error);

                var text = new StringBuilder($"{page.Handles.Count} open handle(s) in process {page.Pid}:\n");
                foreach (var handle in page.Handles.Take(HandlesListed)) text.Append(handle.RowText).Append('\n');
                if (page.Handles.Count > HandlesListed) text.Append($"… and {page.Handles.Count - HandlesListed} more, which search_page reaches.");
                return ToolResult.Ok($"{page.Handles.Count} handles", text.ToString().TrimEnd());
            }),
    ];

    private static ToolResult Outcome(ProcessActionOutcome outcome) =>
        outcome.Done ? ToolResult.Ok(outcome.Message) : ToolResult.Error(outcome.Message);
}
