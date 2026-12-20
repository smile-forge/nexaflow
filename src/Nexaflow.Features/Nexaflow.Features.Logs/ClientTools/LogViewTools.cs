using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Logs.ViewModels;
using System.Collections.Generic;
using System.Linq;

namespace Nexaflow.Features.Logs.ClientTools;

/// <summary>
/// How the log is shown and read beside what the filters fade: scrolling with the tail, the line numbers, the term picked out in colour, and
/// the encoding the lines are read in — each leaving the page as the toolbar control for it does.
/// </summary>
internal static class LogViewTools
{
    public static IReadOnlyList<IClientTool> For(LogViewModel vm) =>
    [
        new DelegateClientTool(
            "set_view_options",
            "Change how the log is shown: follow the end of the log as lines arrive, and show each line's number. Only the options given change.",
            [
                new ClientToolParameter("follow", "Keep the view at the end of the log as it grows.", Required: false, Type: "boolean"),
                new ClientToolParameter("line_numbers", "Show the line numbers.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                await vm.RunOnUiAsync(() =>
                {
                    if (ToolArgs.BoolOrNull(args, "follow") is { } follow) vm.IsAutoScrolling = follow;
                    if (ToolArgs.BoolOrNull(args, "line_numbers") is { } numbers) vm.ShowLineNumbers = numbers;
                });
                return ToolResult.Ok("view options set", $"Following the end {(vm.IsAutoScrolling ? "on" : "off")}, line numbers {(vm.ShowLineNumbers ? "on" : "off")}.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "highlight_term",
            "Pick a word or phrase out in colour wherever it is in the log, or clear it with an empty term. Lines are not faded or removed.",
            [ new ClientToolParameter("term", "The text to highlight; empty clears it.", Required: false) ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var term = ToolArgs.Raw(args, "term", "text") ?? string.Empty;
                await vm.RunOnUiAsync(() => vm.CustomHighlightTerm = term);
                return term.Length == 0 ? ToolResult.Ok("highlight cleared", "Cleared the highlighted term.")
                                        : ToolResult.Ok($"highlighting \"{term}\"", $"Highlighting \"{term}\".");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_encoding",
            "Read the log in another encoding: one of " + string.Join(", ", vm.AvailableEncodings.Select(option => option.Name)) + ".",
            [ new ClientToolParameter("encoding", "The encoding to read the log in.") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var asked = ToolArgs.Str(args, "encoding", "enc");
                var option = vm.AvailableEncodings.FirstOrDefault(each => Plain(each.Name) == Plain(asked));
                if (option is null) return ToolResult.Error($"Unknown encoding '{asked}'. Use one of: {string.Join(", ", vm.AvailableEncodings.Select(each => each.Name))}.");
                await vm.RunOnUiAsync(() => vm.SelectedEncoding = option);
                await vm.Settled;
                return ToolResult.Ok($"encoding: {vm.SelectedEncoding.Name}", $"Reading the log as {vm.SelectedEncoding.Name}.");
            }) { OnScreenOnly = true },
    ];

    private static string Plain(string? name) => (name ?? string.Empty).Replace("-", "").Replace(" ", "").Replace("_", "").ToLowerInvariant();
}
