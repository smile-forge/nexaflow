using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Scratchpad.Models;
using Nexaflow.Features.Scratchpad.ViewModels;

namespace Nexaflow.Features.Scratchpad.ClientTools;

/// <summary>
/// What the user does to the notes already on the board and to its recycle bin: restyle one, send it to the bin, bring it back, let the bin go.
/// A note is named by the id <c>scratchpad_list_notes</c> gives; one in the bin by the id <c>scratchpad_list_recycle_bin</c> gives.
/// </summary>
internal static class ScratchpadBoardTools
{
    private static readonly string[] Colors = ["Yellow", "Blue", "Green", "Pink", "Orange", "Purple", "White"];
    private static readonly string[] Shapes = ["Square", "Rounded", "DiagonalsRounded", "SpeechBubble"];

    public static IReadOnlyList<IClientTool> For(ScratchpadViewModel vm) =>
    [
        new DelegateClientTool(
            "scratchpad_style_note",
            "Restyle one note on the board, as its header ribbon does: its colour (" + string.Join(", ", Colors) + "), its shape (" +
            string.Join(", ", Shapes) + "), whether it is pinned (kept for good, rather than counting down to the bin), and whether it " +
            "lies in front of the others or behind them. Only what is given changes.",
            [
                new ClientToolParameter("id", "The note's id, from scratchpad_list_notes."),
                new ClientToolParameter("color", "A colour for the note.", Required: false),
                new ClientToolParameter("shape", "A shape for the note.", Required: false),
                new ClientToolParameter("pinned", "true to keep the note for good, false to let it count down again.", Required: false, Type: "boolean"),
                new ClientToolParameter("layer", "\"front\" to bring it in front of the other notes, \"back\" to send it behind them.", Required: false),
            ],
            ToolSafety.SafeOperation,
            (args, _) => vm.RunOnBoardAsync(() =>
            {
                if (OnBoard(vm, args) is not { } note) return NoNote(vm, args);

                var color = ToolArgs.Str(args, "color");
                var shape = ToolArgs.Str(args, "shape");
                var layer = ToolArgs.Str(args, "layer")?.ToLowerInvariant();
                var pinned = ToolArgs.BoolOrNull(args, "pinned");
                var pickedColor = color is null ? null : Colors.FirstOrDefault(each => string.Equals(each, color, StringComparison.OrdinalIgnoreCase));
                var pickedShape = shape is null ? null : Shapes.FirstOrDefault(each => string.Equals(each, shape, StringComparison.OrdinalIgnoreCase));
                if (color is not null && pickedColor is null) return ToolResult.Error($"Unknown colour '{color}'. Use one of: {string.Join(", ", Colors)}.");
                if (shape is not null && pickedShape is null) return ToolResult.Error($"Unknown shape '{shape}'. Use one of: {string.Join(", ", Shapes)}.");
                if (layer is not null and not ("front" or "back")) return ToolResult.Error("The layer is \"front\" or \"back\".");
                if (pickedColor is null && pickedShape is null && pinned is null && layer is null) return ToolResult.Error("Nothing to change: give a colour, shape, pinned or layer.");

                if (pickedColor is not null) note.ChangeColorCommand.Execute(pickedColor);
                if (pickedShape is not null) note.ChangeShapeCommand.Execute(pickedShape);
                if (pinned is { } wanted && wanted != note.IsPinned) note.TogglePinCommand.Execute(null);
                if (layer == "front") note.BringToFrontCommand.Execute(null);
                if (layer == "back") note.SendToBackCommand.Execute(null);
                return ToolResult.Ok("note restyled", $"Note [{Id(note)}] is now {note.Color}, {note.Shape}, {(note.IsPinned ? "pinned" : "not pinned")}.");
            })) { OnScreenOnly = true },

        new DelegateClientTool(
            "scratchpad_remove_note",
            "Send one note to the recycle bin, as its close button does. It stays there until the bin is emptied or its days run out, and " +
            "scratchpad_restore_note brings it back.",
            [ new ClientToolParameter("id", "The note's id, from scratchpad_list_notes.") ],
            // The note goes to the recoverable bin, and scratchpad_restore_note brings it back: nothing is lost.
            ToolSafety.SafeOperation,
            (args, _) => vm.RunOnBoardAsync(() =>
            {
                if (OnBoard(vm, args) is not { } note) return NoNote(vm, args);
                note.RemoveCommand.Execute(null);
                return ToolResult.Ok("note removed", $"Note [{Id(note)}] is in the recycle bin.");
            })),

        new DelegateClientTool(
            "scratchpad_list_recycle_bin",
            "List the notes in the recycle bin: each note's id, colour, shape and a one-line preview. The ids are the ones scratchpad_restore_note " +
            "and scratchpad_delete_from_bin take.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => vm.RunOnBoardAsync(() =>
            {
                var binned = vm.RecycleBinSnapshot();
                if (binned.Count == 0) return ToolResult.Ok("recycle bin empty", "The recycle bin is empty.");
                var lines = binned.Select(note => $"[{note.Id}] {note.Color} {note.Shape}\n    {ScratchpadToolHelpers.Preview(note.Content)}");
                return ToolResult.Ok($"{binned.Count} binned note(s)", $"{binned.Count} note(s) in the recycle bin:\n\n" + string.Join("\n", lines));
            }),
            parallelizable: true),

        new DelegateClientTool(
            "scratchpad_restore_note",
            "Bring one note back from the recycle bin onto the board, as the bin's restore button does.",
            [ new ClientToolParameter("id", "The note's id, from scratchpad_list_recycle_bin.") ],
            ToolSafety.SafeOperation,
            (args, _) => vm.RunOnBoardAsync(() =>
            {
                if (InBin(vm, args) is not { } note) return NoBinnedNote(vm, args);
                vm.RestoreNoteCommand.Execute(note);
                return ToolResult.Ok("note restored", $"Note [{Id(note)}] is back on the board.");
            })) { OnScreenOnly = true },

        new DelegateClientTool(
            "scratchpad_delete_from_bin",
            "Delete one note in the recycle bin for good, as the bin's delete button does. It cannot be brought back.",
            [ new ClientToolParameter("id", "The note's id, from scratchpad_list_recycle_bin.") ],
            ToolSafety.RequiresApproval,
            (args, _) => vm.RunOnBoardAsync(() =>
            {
                if (InBin(vm, args) is not { } note) return NoBinnedNote(vm, args);
                vm.DeleteFromBinCommand.Execute(note);
                return ToolResult.Ok("note deleted", $"Note [{Id(note)}] is deleted for good.");
            })),

        new DelegateClientTool(
            "scratchpad_empty_recycle_bin",
            "Delete every note in the recycle bin for good, as the bin's Empty menu item does. They cannot be brought back.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) => vm.RunOnBoardAsync(() =>
            {
                var count = vm.RecycleBinSnapshot().Count;
                vm.EmptyRecycleBinConfirmed();
                return ToolResult.Ok("recycle bin emptied", $"Deleted {count} note(s) from the recycle bin for good.");
            })),

        new DelegateClientTool(
            "scratchpad_show_recycle_bin",
            "Show or hide the recycle bin beside the board, as its toolbar button does.",
            [ new ClientToolParameter("show", "true to show the bin, false to hide it.", Type: "boolean") ],
            ToolSafety.SafeOperation,
            (args, _) => vm.RunOnBoardAsync(() =>
            {
                var show = ToolArgs.Bool(args, "show", true);
                if (show != vm.ShowingRecycleBin) vm.ToggleRecycleBinCommand.Execute(null);
                return ToolResult.Ok(show ? "recycle bin shown" : "recycle bin hidden", show ? "The recycle bin is showing." : "The recycle bin is hidden.");
            })) { OnScreenOnly = true },
    ];

    private static string Id(PostItViewModel note) => note.Note.Id.ToString("N")[..8];

    private static PostItViewModel? OnBoard(ScratchpadViewModel vm, System.Text.Json.Nodes.JsonObject args) => Named(vm.Notes, args);

    private static PostItViewModel? InBin(ScratchpadViewModel vm, System.Text.Json.Nodes.JsonObject args)
    {
        vm.RecycleBinSnapshot();
        return Named(vm.RecycleBinNotes, args);
    }

    /// <summary>The one note whose id starts with the given one, or null for none or for several.</summary>
    private static PostItViewModel? Named(IEnumerable<PostItViewModel> notes, System.Text.Json.Nodes.JsonObject args)
    {
        var id = ToolArgs.Str(args, "id");
        if (string.IsNullOrWhiteSpace(id)) return null;
        var found = notes.Where(note => note.Note.Id.ToString("N").StartsWith(id.Trim(), StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private static ToolResult NoNote(ScratchpadViewModel vm, System.Text.Json.Nodes.JsonObject args)
        => ToolResult.Error($"No note on the board has the id '{ToolArgs.Str(args, "id")}'. Ids come from scratchpad_list_notes.");

    private static ToolResult NoBinnedNote(ScratchpadViewModel vm, System.Text.Json.Nodes.JsonObject args)
        => ToolResult.Error($"No note in the recycle bin has the id '{ToolArgs.Str(args, "id")}'. Ids come from scratchpad_list_recycle_bin.");
}
