using Nexaflow.Features.Code.ViewModels;
using Nexaflow.Features.Common.ClientTools;
using System.Collections.Generic;
using System.Linq;

namespace Nexaflow.Features.Code.ClientTools;

/// <summary>
/// How the editor shows the file and what it reads and saves it in — the toolbar's line numbers and whitespace toggles and its encoding
/// and line-ending selectors — and the text commands, each leaving the page as its control does.
/// </summary>
internal static class CodeViewTools
{
    public static IReadOnlyList<IClientTool> For(CodeViewModel vm) =>
    [
        new DelegateClientTool(
            "set_view_options",
            "Change how the text is shown: line numbers, and marks for spaces, tabs and line ends. Only the options given change.",
            [
                new ClientToolParameter("line_numbers", "Show the line numbers.", Required: false, Type: "boolean"),
                new ClientToolParameter("whitespace", "Show spaces, tabs and line ends as faint marks.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (ToolArgs.BoolOrNull(args, "line_numbers") is { } numbers) vm.ShowLineNumbers = numbers;
                if (ToolArgs.BoolOrNull(args, "whitespace") is { } whitespace) vm.ShowWhitespace = whitespace;
                return Task.FromResult(ToolResult.Ok("view options set",
                    $"Line numbers {(vm.ShowLineNumbers ? "on" : "off")}, whitespace marks {(vm.ShowWhitespace ? "on" : "off")}."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_encoding",
            "Read and save the file in another encoding, reading it again as that: one of " + string.Join(", ", vm.AvailableEncodings.Select(option => option.Name)) + ". " +
            "Asks the user first where there are unsaved edits, which reading again drops.",
            [ new ClientToolParameter("encoding", "The encoding.") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var asked = ToolArgs.Str(args, "encoding", "enc");
                var option = vm.AvailableEncodings.FirstOrDefault(each => Plain(each.Name) == Plain(asked));
                if (option is null) return ToolResult.Error($"Unknown encoding '{asked}'. Use one of: {string.Join(", ", vm.AvailableEncodings.Select(each => each.Name))}.");
                vm.SelectedEncoding = option;
                await vm.Settled;
                return ToolResult.Ok($"encoding: {vm.SelectedEncoding.Name}", $"The encoding is {vm.SelectedEncoding.Name}.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_line_endings",
            "Choose the line endings a save writes: one of " + string.Join(", ", vm.AvailableEols.Select(option => option.Name)) + ". The text on the page is not changed until it is saved.",
            [ new ClientToolParameter("line_endings", "The line endings.") ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                var asked = ToolArgs.Str(args, "line_endings", "eol");
                var option = vm.AvailableEols.FirstOrDefault(each => Plain(each.Name) == Plain(asked) || Plain(each.Name) == Plain(asked + "eol"));
                if (option is null) return Task.FromResult(ToolResult.Error($"Unknown line endings '{asked}'. Use one of: {string.Join(", ", vm.AvailableEols.Select(each => each.Name))}."));
                vm.SelectedEol = option;
                return Task.FromResult(ToolResult.Ok($"line endings: {option.Name}", $"A save will write {option.Name}."));
            }) { OnScreenOnly = true },

        new EditorCommandTool(vm),
    ];

    private static string Plain(string? name) => (name ?? string.Empty).Replace("-", "").Replace(" ", "").Replace("_", "").ToLowerInvariant();
}
