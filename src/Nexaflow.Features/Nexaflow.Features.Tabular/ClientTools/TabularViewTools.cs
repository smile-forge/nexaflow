using System.Globalization;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Tabular.ViewModels;

namespace Nexaflow.Features.Tabular.ClientTools;

/// <summary>
/// What the person does in the filter side panel and with the table's templates: narrow a column to what it holds, and save, list, apply
/// and delete the shapes kept for files like this one. Each leaves the page as the panel's boxes and buttons do.
/// </summary>
internal static class TabularViewTools
{
    public static IReadOnlyList<IClientTool> For(TabularViewModel vm) =>
    [
        new DelegateClientTool(
            "set_column_filter",
            "Narrow the table by one column, as the filter side panel does, and pick the column out there. Which boxes apply follows the column's type " +
            "as the context lists it: text (a word the cell must contain), number (min, max), date (from, to - an ISO date or date-time), " +
            "boolean (show_true, show_false). Pass clear: true to remove the column's filter. Rows are not changed, only which are shown; read_rows honours it.",
            [
                new ClientToolParameter("column", "The column's header, or its number from 1 as the context lists them."),
                new ClientToolParameter("text", "Text columns: a word a cell must contain.", Required: false),
                new ClientToolParameter("min", "Number columns: the least a cell may be.", Required: false, Type: "number"),
                new ClientToolParameter("max", "Number columns: the most a cell may be.", Required: false, Type: "number"),
                new ClientToolParameter("from", "Date columns: the first moment, e.g. 2024-01-15 or 2024-01-15T10:00:00.", Required: false),
                new ClientToolParameter("to", "Date columns: the last moment.", Required: false),
                new ClientToolParameter("show_true", "Boolean columns: show the rows reading true.", Required: false, Type: "boolean"),
                new ClientToolParameter("show_false", "Boolean columns: show the rows reading false.", Required: false, Type: "boolean"),
                new ClientToolParameter("clear", "true to remove the column's filter.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, ct) =>
            {
                var told = string.Empty;
                await vm.RunOnUiAsync(() => told = Apply(vm, args));
                if (told.Length > 0 && told.StartsWith("error:", StringComparison.Ordinal)) return ToolResult.Error(told[6..].Trim());
                await vm.FilterSettledAsync(ct);
                return ToolResult.Ok("column filter set", $"{told} {vm.ShownRowCount} row(s) are shown.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "list_templates",
            "List the table templates saved: each one's name, the files it applies to, and whether it fits this file (its separator, header and field count). " +
            "A template is a shape kept for files like this one.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                var saved = vm.SavedTemplates();
                if (saved.Count == 0) return Task.FromResult(ToolResult.Ok("no templates", "No table templates are saved."));
                var lines = saved.Select(item => $"{item.Name} - {item.ScopeSummary} - {(item.IsCompatible ? "fits this file" : item.CompatibilityNote)}");
                return Task.FromResult(ToolResult.Ok($"{saved.Count} template(s)", string.Join("\n", lines)));
            },
            parallelizable: true),

        new DelegateClientTool(
            "apply_template",
            "Shape this table by a saved template, as the Apply Template panel does, replacing the shape it has now. A template that does not fit this file " +
            "is put to the user first.",
            [ new ClientToolParameter("name", "The template's name, from list_templates.") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var item = Named(vm, args);
                if (item is null) return NoTemplate(vm, args);
                await vm.ApplyTemplateNamedAsync(item);
                return ToolResult.Ok("template applied", $"Shaped the table by '{item.Name}'.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "save_template",
            "Save this table's shape as a template, as Template This does: it is applied to a folder's files, to files matching a glob, or only when picked. " +
            "Writes the settings.",
            [
                new ClientToolParameter("name", "The template's name."),
                new ClientToolParameter("scope", "\"folder\" (the files in this file's folder), \"glob\" or \"manual\" (only when picked). Default folder.", Required: false),
                new ClientToolParameter("glob", "For scope glob: the file-name pattern, e.g. *.csv (this file's extension when not given).", Required: false),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var told = string.Empty;
                await vm.RunOnUiAsync(() => told = Save(vm, args));
                return told.StartsWith("error:", StringComparison.Ordinal) ? ToolResult.Error(told[6..].Trim()) : ToolResult.Ok("template saved", told);
            }),

        new DelegateClientTool(
            "delete_template",
            "Delete a saved table template, as its delete button does. Files it applied to are no longer shaped by it.",
            [ new ClientToolParameter("name", "The template's name, from list_templates.") ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var item = Named(vm, args);
                if (item is null) return NoTemplate(vm, args);
                await vm.RunOnUiAsync(() => vm.DeleteTemplateCommand.Execute(item));
                return ToolResult.Ok("template deleted", $"Deleted the template '{item.Name}'.");
            }),
    ];

    /// <summary>Sets the filter in the column's editor, as the panel's boxes do. Runs on the UI thread. Starts with "error:" when it cannot.</summary>
    private static string Apply(TabularViewModel vm, JsonObject args)
    {
        var which = ToolArgs.Str(args, "column", "name");
        var column = Column(vm, which);
        if (column is null) return $"error: No column '{which}'. The columns are: {string.Join(", ", vm.Columns.Select((c, i) => $"[{i + 1}] {c.Header}"))}.";

        if (ToolArgs.BoolOrNull(args, "clear") == true)
        {
            Reset(column.FilterEditor);
            column.IsSelected = false;
            return $"Removed the filter on '{column.Header}'.";
        }

        switch (column.FilterEditor)
        {
            case TextFilterEditor words:
                if (ToolArgs.Raw(args, "text") is not { } text) return "error: A text column is filtered by 'text'.";
                column.IsSelected = true;
                words.Text = text;
                break;
            case NumberFilterEditor numbers:
                if (args["min"] is null && args["max"] is null) return "error: A number column is filtered by 'min' and/or 'max'.";
                column.IsSelected = true;
                if (args["min"] is not null) numbers.MinText = ToolArgs.DoubleOrNull(args, "min")?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                if (args["max"] is not null) numbers.MaxText = ToolArgs.DoubleOrNull(args, "max")?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                break;
            case DateFilterEditor dates:
                if (args["from"] is null && args["to"] is null) return "error: A date column is filtered by 'from' and/or 'to'.";
                if (!Moment(args, "from", out var from, out var fromTime) || !Moment(args, "to", out var to, out var toTime))
                    return "error: Dates are ISO, like 2024-01-15 or 2024-01-15T10:00:00.";
                column.IsSelected = true;
                if (args["from"] is not null) { dates.FromTime = fromTime; dates.FromDate = from; }
                if (args["to"] is not null)   { dates.ToTime = toTime;     dates.ToDate = to; }
                break;
            case TruthFilterEditor truths:
                if (ToolArgs.BoolOrNull(args, "show_true") is null && ToolArgs.BoolOrNull(args, "show_false") is null)
                    return "error: A boolean column is filtered by 'show_true' and/or 'show_false'.";
                column.IsSelected = true;
                if (ToolArgs.BoolOrNull(args, "show_true") is { } showTrue)   truths.ShowTrue = showTrue;
                if (ToolArgs.BoolOrNull(args, "show_false") is { } showFalse) truths.ShowFalse = showFalse;
                break;
        }

        return $"Filtered '{column.Header}' ({column.DisplayType}).";
    }

    private static void Reset(ColumnFilterEditor editor)
    {
        switch (editor)
        {
            case TextFilterEditor words:    words.Text = string.Empty; break;
            case NumberFilterEditor number: number.MinText = string.Empty; number.MaxText = string.Empty; break;
            case DateFilterEditor dates:    dates.FromDate = null; dates.ToDate = null; break;
            case TruthFilterEditor truths:  truths.ShowTrue = true; truths.ShowFalse = true; break;
        }
    }

    /// <summary>An ISO date or date-time, as the date box's day and the time box's HH:mm:ss; false when it is given and does not read.</summary>
    private static bool Moment(JsonObject args, string name, out DateTime? day, out string time)
    {
        day = null;
        time = string.Empty;
        if (ToolArgs.Str(args, name) is not { Length: > 0 } said) return args[name] is null;
        if (!DateTime.TryParse(said, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        day = parsed.Date;
        if (parsed.TimeOfDay != TimeSpan.Zero) time = parsed.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        return true;
    }

    private static TabularColumnViewModel? Column(TabularViewModel vm, string? which)
    {
        if (string.IsNullOrWhiteSpace(which)) return null;
        if (int.TryParse(which, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= vm.Columns.Count)
            return vm.Columns[number - 1];
        return vm.Columns.FirstOrDefault(column => string.Equals(column.Header, which.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Opens Template This, fills it as the person does and saves it. Runs on the UI thread. Starts with "error:" when it cannot.</summary>
    private static string Save(TabularViewModel vm, JsonObject args)
    {
        var name = ToolArgs.Str(args, "name");
        if (string.IsNullOrWhiteSpace(name)) return "error: A template needs a name.";
        var scope = (ToolArgs.Str(args, "scope") ?? "folder").ToLowerInvariant() switch
        {
            "folder" => (Templates.TemplateScope?)Templates.TemplateScope.Folder,
            "glob"   => Templates.TemplateScope.Glob,
            "manual" => Templates.TemplateScope.Manual,
            _        => null,
        };
        if (scope is not { } chosen) return "error: The scope is folder, glob or manual.";

        vm.OpenTemplateThisCommand.Execute(null);
        vm.TemplateName = name.Trim();
        vm.SelectedScope = chosen;
        if (ToolArgs.Str(args, "glob") is { Length: > 0 } glob) vm.GlobPattern = glob;


        vm.SaveTemplateCommand.Execute(null);
        return $"Saved the template '{name.Trim()}' ({chosen}).";
    }

    private static TemplateItemViewModel? Named(TabularViewModel vm, JsonObject args)
    {
        var name = ToolArgs.Str(args, "name");
        return string.IsNullOrWhiteSpace(name) ? null
             : vm.SavedTemplates().FirstOrDefault(item => string.Equals(item.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static ToolResult NoTemplate(TabularViewModel vm, JsonObject args)
        => ToolResult.Error($"No template named '{ToolArgs.Str(args, "name")}'. The saved ones are: {string.Join(", ", vm.SavedTemplates().Select(item => item.Name))}.");
}
