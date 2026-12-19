using System.Globalization;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Images.Editing.Layers;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Theming;

using SkiaSharp;

namespace Nexaflow.Features.Images.ClientTools;

/// <summary>
/// The annotations the markup tools mark, for the assistant: listed with ids for describe_picture, and changed or removed as the
/// markup panel's Select does — each selected as a click selects it, then set by the controls a person sets.
/// </summary>
internal sealed class ArtistNoteTools(ArtistViewModel artist, IShellServices? shell)
{
    public IReadOnlyList<IClientTool> All() =>
    [
        new DelegateClientTool(
            "edit_annotations",
            "Change or remove annotations — the notes the markup tools mark, which describe_picture lists with their ids — as the markup "
          + "panel's Select does: each one changed is selected and set by the panel's controls, a step the user can undo. 'change' "
          + "[{\"id\", \"text\"?, \"colour\"?: \"#RRGGBB\", \"weight\"?: 1-20 (a line's), \"size\"?: 1-20 (text's), \"font\"?, "
          + "\"backing\"?: true|false (text's plate), \"fill\"?: true|false (a box's wash)}]; 'remove' the ids; 'clear' true removes "
          + "every one. Answers with the annotations as they now stand. " + ArtistTools.Coordinates,
            [
                new ClientToolParameter("change", "The annotations to change, each with its id and what to set.", Required: false, Type: "array", ItemType: "object"),
                new ClientToolParameter("remove", "The ids of annotations to remove.", Required: false, Type: "array", ItemType: "string"),
                new ClientToolParameter("clear", "true to remove every annotation.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) => await EditAsync(args)),
    ];

    private sealed record NoteChange(string Id, string? Text, string? Colour, double? Weight, double? Size, string? Font, bool? Backing, bool? Fill);

    private async Task<ToolResult> EditAsync(JsonObject args)
    {
        var changes = new List<NoteChange>();
        if (args["change"] is JsonArray asked)
            foreach (var node in asked)
            {
                if (node is not JsonObject change || change["id"]?.GetValue<string>() is not { Length: > 0 } id)
                    return ToolResult.Error("no such change", "Each change is {\"id\", and what to set}.");
                double? weight = Number(change["weight"]), size = Number(change["size"]);
                if (weight is < 1 or > 20 || size is < 1 or > 20) return ToolResult.Error("no such weight", "weight and size are 1 to 20.");
                var colour = change["colour"]?.GetValue<string>();
                if (colour is not null && !IsHex(colour)) return ToolResult.Error("no such colour", "A colour is #RRGGBB.");
                changes.Add(new NoteChange(id, change["text"]?.GetValue<string>(), colour, weight, size, change["font"]?.GetValue<string>(),
                                           Flag(change["backing"]), Flag(change["fill"])));
            }
        var removed = (args["remove"] as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").ToList() ?? [];
        bool clear = ToolArgs.Bool(args, "clear");
        if (changes.Count == 0 && removed.Count == 0 && !clear) return ToolResult.Error("nothing to edit", "Give change, remove or clear.");

        return await OnUiAsync(() =>
        {
            if (!artist.IsEditing) return ToolResult.Error("no picture", "No picture is open in this Artist tab.");
            if (artist.CurrentDocument?.Picture.Active is MarkupLayer { Locked: true })
                return ToolResult.Error("notes locked", "The notes layer is locked: unlock it with edit_layers ({\"op\": \"set\", \"locked\": false}).");
            var editor = artist.Editor;
            var held = editor.Annotations.ToDictionary(e => ArtistTools.ShortId(e.Id), e => e);
            foreach (var id in changes.Select(c => c.Id).Concat(removed))
                if (!held.ContainsKey(id)) return ToolResult.Error("no such annotation", $"There is no annotation '{id}': describe_picture lists them.");
            foreach (var change in changes)
            {
                if (change.Text is not null && held[change.Id] is not MarkupText) return ToolResult.Error("not text", $"'{change.Id}' is not text: only text has words to change.");
                if (change.Font is { } font && !editor.FontFamilies.Contains(font, StringComparer.OrdinalIgnoreCase))
                    return ToolResult.Error("no such font", $"'{font}' is not a font on this machine.");
            }

            editor.Tool = EditTool.Markup;
            editor.MarkupTool = MarkupTool.Select;
            foreach (var change in changes)
            {
                editor.SelectAnnotation(held[change.Id].Id);
                if (change.Colour is { } colour) editor.InkColour = ColorSpec.Parse(colour);
                if (change.Weight is { } weight) editor.Weight = weight;
                if (change.Size is { } size) editor.TextSize = size;
                if (change.Font is { } font) editor.FontFamily = editor.FontFamilies.First(f => string.Equals(f, font, StringComparison.OrdinalIgnoreCase));
                if (change.Backing is { } backing) editor.TextBacking = backing;
                if (change.Fill is { } fill) editor.FillBoxes = fill;
                if (change.Text is { } text) editor.SelectedText = text;
            }
            foreach (var id in removed)
            {
                editor.SelectAnnotation(held[id].Id);
                editor.DeleteSelectedCommand.Execute(null);
            }
            if (clear) editor.ClearMarkupCommand.Execute(null);
            var now = Described(artist);
            return ToolResult.Ok("annotations changed", now is null ? "There are no annotations now." : now.ToJsonString());
        });
    }

    /// <summary>The annotations the markup tools mark, each with its id, kind, where it lies on the canvas, colour, and words for text;
    /// null where there are none.</summary>
    internal static JsonArray? Described(ArtistViewModel artist)
    {
        var notes = artist.Editor.Annotations;
        if (notes.Count == 0) return null;
        var toCanvas = artist.CurrentDocument?.Picture.Active is MarkupLayer active ? active.Placement.ToMatrix() : SKMatrix.Identity;
        JsonArray At(MarkupPoint p)
        {
            var mapped = toCanvas.MapPoint((float)p.X, (float)p.Y);
            return new JsonArray(Math.Round(mapped.X, 1), Math.Round(mapped.Y, 1));
        }
        return new JsonArray([.. notes.Select(element =>
        {
            var described = new JsonObject { ["id"] = ArtistTools.ShortId(element.Id) };
            switch (element)
            {
                case MarkupArrow arrow:
                    (described["kind"], described["from"], described["to"]) = ("arrow", At(arrow.From), At(arrow.To));
                    break;
                case MarkupBox box:
                    (described["kind"], described["from"], described["to"], described["filled"]) = ("box", At(box.Corner), At(box.OppositeCorner), box.Fill != 0);
                    break;
                case MarkupStroke stroke:
                    described["kind"] = stroke.Style == StrokeStyle.Highlighter ? "highlighter" : "pen";
                    described["points"] = new JsonArray([.. stroke.Points.Select(p => (JsonNode)At(p))]);
                    break;
                case MarkupText text:
                    (described["kind"], described["at"], described["text"], described["font"], described["backing"]) = ("text", At(text.Anchor), text.Text, text.FontFamily, text.Backing != 0);
                    break;
            }
            described["colour"] = $"#{element.Color & 0xFFFFFF:X6}";
            return (JsonNode)described;
        })]);
    }

    private static double? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var number) ? number
        : node is JsonValue text && text.TryGetValue<string>(out var words) && double.TryParse(words, NumberStyles.Float, CultureInfo.InvariantCulture, out var read) ? read : null;

    private static bool? Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    private static bool IsHex(string text) => text.Trim().TrimStart('#') is { Length: 6 } hex && hex.All(Uri.IsHexDigit);

    private async Task<T> OnUiAsync<T>(Func<T> read)
    {
        T value = default!;
        if (shell is null) value = read();
        else await shell.RunOnUiAsync(() => value = read());
        return value;
    }
}
