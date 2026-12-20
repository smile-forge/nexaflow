using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Text.Model;
using Nexaflow.Features.Text.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Nexaflow.Features.Text.ClientTools;

/// <summary>
/// What the reader's toolbar does that is not editing the words: going to a line, stepping through what was found, taking back and
/// writing again, how the page is shown, the encoding it is read in, whether it is being edited, and splitting the file in parts.
/// Each leaves the page as the control for it does.
/// </summary>
internal static class TextViewTools
{
    public static IReadOnlyList<IClientTool> For(TextViewModel vm) =>
    [
        new DelegateClientTool(
            "go_to_line",
            "Move the reader to a line of the file (1-based; past the last is the last), centred on the page.",
            [ new ClientToolParameter("line", "The line to go to (1-based).", Type: "number") ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                var line = ToolArgs.IntOrNull(args, "line");
                return Task.FromResult(line is not null && vm.TryGoToLine(line.Value)
                    ? ToolResult.Ok($"went to line {line}", $"Went to line {line}.")
                    : ToolResult.Error("Give a line from 1 to the last line of the file."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "step_through_matches",
            "Move to the next or the previous match of the search showing on the page (start one with find_text).",
            [ new ClientToolParameter("direction", "\"next\" (default) or \"previous\".", Required: false) ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (!vm.IsSearchActive) return Task.FromResult(ToolResult.Error("No search is showing; call find_text first."));
                var back = string.Equals(ToolArgs.Str(args, "direction"), "previous", System.StringComparison.OrdinalIgnoreCase);
                (back ? vm.FindPreviousCommand : vm.FindNextCommand).Execute(null);
                return Task.FromResult(ToolResult.Ok(back ? "previous match" : "next match", back ? "Moved to the previous match." : "Moved to the next match."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_view_options",
            "Change how the text is shown: wrap long lines, show line numbers, follow the file when another program changes it. " +
            "Only the options given change.",
            [
                new ClientToolParameter("word_wrap", "Wrap long lines.", Required: false, Type: "boolean"),
                new ClientToolParameter("line_numbers", "Show the line numbers.", Required: false, Type: "boolean"),
                new ClientToolParameter("follow_changes", "Show what another program writes in the file as it does.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (ToolArgs.BoolOrNull(args, "word_wrap") is { } wrap) vm.WordWrap = wrap;
                if (ToolArgs.BoolOrNull(args, "line_numbers") is { } numbers) vm.ShowLineNumbers = numbers;
                if (ToolArgs.BoolOrNull(args, "follow_changes") is { } follow && follow != vm.IsMonitoring) vm.ToggleMonitoringCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok("view options set",
                    $"Word wrap {(vm.WordWrap ? "on" : "off")}, line numbers {(vm.ShowLineNumbers ? "on" : "off")}, following changes {(vm.IsMonitoring ? "on" : "off")}."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_encoding",
            "Read the file in another encoding: one of " + string.Join(", ", vm.AvailableEncodings.Select(option => option.Name)) + ". Not while the file is being edited.",
            [ new ClientToolParameter("encoding", "The encoding to read the file in.") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var asked = ToolArgs.Str(args, "encoding", "enc");
                var option = vm.AvailableEncodings.FirstOrDefault(each => Plain(each.Name) == Plain(asked));
                if (option is null) return ToolResult.Error($"Unknown encoding '{asked}'. Use one of: {string.Join(", ", vm.AvailableEncodings.Select(each => each.Name))}.");
                if (!vm.CanChangeEncoding) return ToolResult.Error("The encoding cannot be changed while the file is being edited.");
                vm.SelectedEncoding = option;
                await vm.Settled;
                return ToolResult.Ok($"encoding: {vm.SelectedEncoding.Name}", $"Reading the file as {vm.SelectedEncoding.Name}.");
            }),

        new DelegateClientTool(
            "undo",
            "Take back the last thing written in the document, as the Undo button does. Only while editing.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (!vm.IsEditing || !vm.Editor.CanUndo) return Task.FromResult(ToolResult.Error("There is nothing to take back."));
                vm.Editor.Undo();
                return Task.FromResult(ToolResult.Ok("undone", "Took back the last edit."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "redo",
            "Write again what was last taken back, as the Redo button does. Only while editing.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (!vm.IsEditing || !vm.Editor.CanRedo) return Task.FromResult(ToolResult.Error("There is nothing to write again."));
                vm.Editor.Redo();
                return Task.FromResult(ToolResult.Ok("redone", "Wrote the last undone edit again."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_editing",
            "Start or stop editing the file, as the Edit button does. Stopping asks the reader first where there are unsaved edits, and drops them if they agree.",
            [ new ClientToolParameter("editing", "True to start editing, false to go back to reading.", Type: "boolean") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var wanted = ToolArgs.Bool(args, "editing");
                if (wanted == vm.IsEditing) return ToolResult.Ok("no change", wanted ? "The file is already being edited." : "The file is already being read.");
                if (wanted) return await vm.Shell.RunOnUiAsync(() => vm.EnsureEditingAsync())
                    ? ToolResult.Ok("editing", "The file is now being edited.")
                    : ToolResult.Error("Another program is writing this file, so it can't be edited now.");
                await vm.ToggleEditingCommand.ExecuteAsync(null);
                return vm.IsEditing ? ToolResult.Ok("still editing", "The reader chose to keep the unsaved edits, so the file is still being edited.")
                                    : ToolResult.Ok("reading", "Stopped editing.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "split_file",
            "Split the file into parts written beside it — by a number of lines a part, by megabytes a part, or at every line a regular expression matches. " +
            "Runs in the background and the file itself is left as it is.",
            [
                new ClientToolParameter("mode", "\"lines\", \"size\" (megabytes) or \"regex\"."),
                new ClientToolParameter("value", "Lines a part, megabytes a part, or the pattern."),
            ],
            ToolSafety.RequiresApproval,
            async (args, ct) =>
            {
                var mode = ToolArgs.Str(args, "mode")?.ToLowerInvariant() switch
                {
                    "lines" or "line" => (SplitMode?)SplitMode.ByLineCount,
                    "size" or "megabytes" => SplitMode.BySize,
                    "regex" or "pattern" => SplitMode.ByRegex,
                    _ => null,
                };
                if (mode is null) return ToolResult.Error("The mode is lines, size or regex.");
                var value = ToolArgs.Raw(args, "value") ?? string.Empty;
                if (!SplitPlan.TryRead(mode.Value, value, out _, out var problemKey)) return ToolResult.Error(Str.Get(problemKey));
                if (!await vm.Shell.RunOnUiAsync(() => vm.StartSplitAsync(mode.Value, value))) return ToolResult.Error("The file is not there to split.");
                return ToolResult.Ok("split started", "Splitting the file in the background; the reader is told when it is done.");
            },
            parallelizable: false),
    ];

    private static string Plain(string? name) => (name ?? string.Empty).Replace("-", "").Replace(" ", "").Replace("_", "").ToLowerInvariant();
}
