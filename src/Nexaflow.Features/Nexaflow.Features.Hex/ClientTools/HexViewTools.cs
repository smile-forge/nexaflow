using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Hex.Models;
using Nexaflow.Features.Hex.ViewModels;
using System.Collections.Generic;
using System.IO;

namespace Nexaflow.Features.Hex.ClientTools;

/// <summary>
/// What the toolbar does beside reading and overwriting bytes: whether typing overwrites, inserts or only reads, taking an edit back and
/// writing it again, the decoded pane beside the bytes, and saving the edited file as another.
/// </summary>
internal static class HexViewTools
{
    public static IReadOnlyList<IClientTool> For(HexViewModel vm) =>
    [
        new DelegateClientTool(
            "set_edit_mode",
            "Choose what typing in the byte grid does: \"readonly\" (nothing), \"overwrite\" (replaces the byte under the cursor) or \"insert\" (adds bytes).",
            [ new ClientToolParameter("mode", "\"readonly\", \"overwrite\" or \"insert\".") ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                switch (ToolArgs.Str(args, "mode")?.Replace("-", "").Replace("_", "").ToLowerInvariant())
                {
                    case "readonly": vm.SetModeReadOnlyCommand.Execute(null); break;
                    case "overwrite": vm.SetModeOverwriteCommand.Execute(null); break;
                    case "insert": vm.SetModeInsertCommand.Execute(null); break;
                    default: return Task.FromResult(ToolResult.Error("The mode is readonly, overwrite or insert."));
                }
                return Task.FromResult(ToolResult.Ok($"edit mode: {vm.EditMode}", $"Typing in the grid is now {vm.EditMode}."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "undo",
            "Take back the last edit made to the bytes, as the Undo button does.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (!vm.UndoCommand.CanExecute(null)) return Task.FromResult(ToolResult.Error("There is nothing to take back."));
                vm.UndoCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok("undone", "Took back the last edit."));
            }),

        new DelegateClientTool(
            "redo",
            "Make again the last edit that was taken back, as the Redo button does.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (!vm.RedoCommand.CanExecute(null)) return Task.FromResult(ToolResult.Error("There is nothing to make again."));
                vm.RedoCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok("redone", "Made the last undone edit again."));
            }),

        new DelegateClientTool(
            "show_decoded_pane",
            "Show or hide the pane beside the bytes that reads them as text in the chosen encoding.",
            [ new ClientToolParameter("show", "True to show the decoded pane, false to hide it.", Type: "boolean") ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                vm.ShowEvaluatePane = ToolArgs.Bool(args, "show", true);
                return Task.FromResult(ToolResult.Ok(vm.ShowEvaluatePane ? "decoded pane shown" : "decoded pane hidden",
                                                     vm.ShowEvaluatePane ? "The decoded pane is shown." : "The decoded pane is hidden."));
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "save_as",
            "Save all edits as another file, which the page then shows. The original file is left as it is.",
            [ new ClientToolParameter("path", "The full path of the file to write.") ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var path = ToolArgs.Str(args, "path");
                if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path)) return ToolResult.Error("Give the full path of the file to write.");
                if (!vm.IsModified) return ToolResult.Ok("nothing to save", "There are no unsaved edits.");
                return await vm.SaveToFromToolAsync(path)
                    ? ToolResult.Ok("saved as", $"Saved the file as {path}; the page now shows that file.")
                    : ToolResult.Error("save failed", "The save did not complete; the file may be read-only or in use.");
            },
            parallelizable: false),
    ];
}
