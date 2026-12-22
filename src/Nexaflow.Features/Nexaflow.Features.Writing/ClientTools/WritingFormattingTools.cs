using System.Text;

using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Search;

namespace Nexaflow.Features.Writing.ClientTools;

/// <summary>
/// The formatting palette of a document written as formatting, as the assistant sets it: what the page's toolbar offers where the caret
/// stands — a Word document's font, size, colour, bold, italic, underline, paragraph style and alignment, each saying what the document says
/// there now — and the way to put the caret where the words are (<c>select_text</c>). A control is used as its button, list or box is, over what
/// is picked out, or the word the caret stands in; the change is a step of the document the reader edits, so it shows, is taken back with
/// Ctrl+Z and is saved as the reader's own is.
/// </summary>
internal static class WritingFormattingTools
{
    public static IReadOnlyList<IClientTool> For(WritingViewModel vm) =>
        vm.OffersEditing ? [ListFormatting(vm), ApplyFormatting(vm), SelectText(vm)] : [SelectText(vm)];

    private static IClientTool ListFormatting(WritingViewModel vm) =>
        new DelegateClientTool(
            "list_formatting",
            "List the formatting the page's toolbar offers where the caret stands, or over what is picked out: each control's id, what it is called, " +
            "its kind (button, choice or entry), the value the document has there now and the values it takes. Use select_text first to put the " +
            "caret on the words to format; apply_formatting then sets one of these.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => await vm.FormatFromToolAsync(ribbon => ribbon is null
                ? ToolResult.Ok("no formatting", "The page offers no formatting where the caret stands.")
                : ToolResult.Ok($"{ribbon.Controls.Count} formatting control(s)", Listed(ribbon))));

    private static IClientTool ApplyFormatting(WritingViewModel vm) =>
        new DelegateClientTool(
            "apply_formatting",
            "Set one control of the formatting toolbar over what is picked out, or the word the caret stands in, as using it by hand does: a button " +
            "is pressed, a choice takes one of its options (by id or name), an entry takes a value (a font, a size in points, a style). Toggles " +
            "such as bold or italic are a choice with the one option 'on', which switches the formatting off again where all of it is already set. " +
            "Unsaved until save_file.",
            [
                new ClientToolParameter("control", "The control's id, as list_formatting names it - docx-bold, docx-font, docx-size, docx-color, docx-style."),
                new ClientToolParameter("value", "For a choice, the option's id or name; for an entry, the value to enter. Not needed for a button or a toggle.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var control = ToolArgs.Str(args, "control", "id");
                if (string.IsNullOrWhiteSpace(control)) return ToolResult.Error("Name the control: its id, as list_formatting gives it.");
                var value = ToolArgs.Raw(args, "value");

                return await vm.FormatFromToolAsync(ribbon => Apply(vm, ribbon, control.Trim(), value));
            },
            parallelizable: false);

    private static IClientTool SelectText(WritingViewModel vm) =>
        new DelegateClientTool(
            "select_text",
            "Pick out words of the document, as dragging across them does" + (vm.OffersEditing ? ", so that the formatting tools act on them" : "") +
            ": the nth match of the text or regular expression, or the whole document with all=true. Changes only what is picked out, and shows the match.",
            [
                new ClientToolParameter("query", "Text or regular expression to pick out. Not needed with all=true.", Required: false),
                new ClientToolParameter("occurrence", "Which match, counting from 1 (default 1).", Required: false, Type: "number"),
                new ClientToolParameter("regex", "Treat the query as a regular expression.", Required: false, Type: "boolean"),
                new ClientToolParameter("case_sensitive", "Match case.", Required: false, Type: "boolean"),
                new ClientToolParameter("all", "true to pick out the whole document.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, ct) =>
            {
                if (ToolArgs.Bool(args, "all"))
                    return await vm.SelectAllFromToolAsync() ? ToolResult.Ok("selected all", "The whole document is picked out.") : ToolResult.Error("There is nothing on the page to pick out.");

                var query = ToolArgs.Raw(args, "query", "q", "text");
                if (string.IsNullOrEmpty(query)) return ToolResult.Error("Give the text to pick out, or all=true.");

                var occurrence = Math.Max(1, ToolArgs.Int(args, "occurrence", 1));
                var (count, picked) = await vm.SelectMatchFromToolAsync(new SearchRequest(query, ToolArgs.Bool(args, "regex"), ToolArgs.Bool(args, "case_sensitive")), occurrence, ct);

                if (count == 0) return ToolResult.Error($"'{query}' is not in the document.");
                return picked is { } words
                    ? ToolResult.Ok($"selected '{query}' {occurrence}", $"Picked out match {occurrence} of {count}: \"{words}\".")
                    : ToolResult.Error($"There are only {count} match(es) of '{query}'; asked for the {occurrence}.");
            });

    /// <summary>Each control on a line: id, name, kind, what the document says now and what it takes.</summary>
    private static string Listed(ContentRibbon ribbon)
    {
        var text = new StringBuilder();
        foreach (var control in ribbon.Controls)
        {
            text.Append(control.Id).Append(" | ").Append(control.Name).Append(" | ");
            switch (control)
            {
                case MiniRibbonChoice choice:
                    text.Append("choice | now: ").Append(choice.Current ?? "none").Append(" | options: ")
                        .Append(string.Join(", ", choice.Options.Select(option => option.Id == option.Name ? option.Id : $"{option.Id} ({option.Name})")));
                    break;
                case MiniRibbonEntry entry:
                    text.Append("entry | now: ").Append(string.IsNullOrEmpty(entry.Current) ? "none" : entry.Current).Append(" | usual: ").Append(string.Join(", ", entry.Listed));
                    break;
                case MiniRibbonButton button:
                    text.Append(button.Disabled ? "button (disabled here)" : "button");
                    break;
                default:
                    text.Append("control");
                    break;
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    /// <summary>Uses <paramref name="id"/> on <paramref name="ribbon"/> as its button, list or box is used, and says what the document then says.</summary>
    private static ToolResult Apply(WritingViewModel vm, ContentRibbon? ribbon, string id, string? value)
    {
        if (ribbon is null) return ToolResult.Error("The page offers no formatting where the caret stands.");
        if (ribbon.Controls.FirstOrDefault(found => string.Equals(found.Id, id, StringComparison.OrdinalIgnoreCase)) is not { } control)
            return ToolResult.Error($"No control '{id}' here. list_formatting names them: {string.Join(", ", ribbon.Controls.Select(found => found.Id))}.");

        var before = vm.Source;

        switch (control)
        {
            case MiniRibbonButton { Disabled: true }:
                return ToolResult.Error($"'{control.Name}' can do nothing where the caret stands.");

            case MiniRibbonButton button:
                ribbon.Use(edit => button.Pressed(edit));
                break;

            case MiniRibbonChoice choice:
            {
                var option = string.IsNullOrWhiteSpace(value) && choice.Options.Count == 1
                    ? choice.Options[0]
                    : choice.Options.FirstOrDefault(found => string.Equals(found.Id, value?.Trim(), StringComparison.OrdinalIgnoreCase))
                      ?? choice.Options.FirstOrDefault(found => string.Equals(found.Name, value?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (option is null)
                    return ToolResult.Error($"'{value}' is not an option of '{control.Name}': {string.Join(", ", choice.Options.Select(found => found.Id))}.");

                ribbon.Use(edit => choice.Chosen(edit, option));
                break;
            }

            case MiniRibbonEntry entry:
                if (string.IsNullOrWhiteSpace(value)) return ToolResult.Error($"'{control.Name}' takes a value: {string.Join(", ", entry.Listed.Take(8))} or another.");
                if (entry.Accepts is { } accepts && !accepts(value.Trim())) return ToolResult.Error($"'{value}' is not a value '{control.Name}' takes.");

                ribbon.Use(edit => entry.Entered(edit, value.Trim()));
                break;

            default:
                return ToolResult.Error($"'{id}' cannot be used from here.");
        }

        if (vm.Source == before)
            return ToolResult.Error($"'{control.Name}' changed nothing: nothing is picked out where the caret stands, or the document already says that.");

        return ToolResult.Ok($"set {control.Name}", $"Set '{control.Name}'. Unsaved - call save_file to persist.");
    }
}
