using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Search;

namespace Nexaflow.Features.Writing.ClientTools;

/// <summary>
/// The assistant's tools for a document on a Writing page, counted in its format's units (<see cref="IWritingFormat.Unit"/>): lines of the
/// source for one written as it is typed, the paragraphs it draws for one written as formatting — <c>read_lines</c> or
/// <c>read_paragraphs</c>, and so on. Read it whole or a stretch at a time, find in it, copy what is on screen; and, with approval, write a
/// stretch of it, find and replace, save — and, where its format has them, write it whole and switch its view.
/// <para>
/// Every write goes through the page (<see cref="WritingViewModel.WriteFromToolAsync"/>): editing started first, as the reader's own is, and
/// the change made in the one document the reader edits — so it shows, is taken back with Ctrl+Z, and is saved as theirs is.
/// </para>
/// </summary>
internal static class WritingTools
{
    /// <summary>The most units one read hands over.</summary>
    private const int ReadCap = 1000;

    /// <summary>The most characters read_document hands over at once; a longer document is read on a stretch at a time.</summary>
    private const int DocumentCap = 200_000;

    private const string WrittenElsewhere = "Another program is writing this file, so it can't be edited now.";

    public static IReadOnlyList<IClientTool> For(WritingViewModel vm)
    {
        var unit = vm.Format.Unit.Named();
        var tools = new List<IClientTool>
        {
            ReadDocument(vm, unit),
            ReadUnits(vm, unit),
            FindText(vm, unit),
            CopyVisibleText(vm),
            EditUnits(vm, unit),
            ReplaceInRange(vm, unit),
            ReplaceAll(vm),
            SaveFile(vm),
        };

        if (vm.Format.WritesAsTyped) tools.Add(SetDocument(vm));
        if (vm.HasViewChoice) tools.Add(SetViewMode(vm));
        if (vm.Format.Unit == WritingUnit.Paragraphs) tools.AddRange(WritingFormattingTools.For(vm));
        tools.AddRange(WritingViewTools.For(vm));
        return tools;
    }

    // ── Reading (auto-run) ──────────────────────────────────────────────────

    private static IClientTool ReadDocument(WritingViewModel vm, string unit) => new DelegateClientTool(
        "read_document",
        (vm.Format.Unit == WritingUnit.Paragraphs ? "Read the whole document as the words it draws, a paragraph to a line" : "Read the whole document's source") +
        $" (reflects unsaved edits). A long one is read in part — read_{unit}s goes on from where it stops.",
        [],
        ToolSafety.SafeOperation,
        (_, _) =>
        {
            var units = vm.Units;
            var text = units.Text;
            if (text.Length == 0) return Task.FromResult(ToolResult.Ok("document is empty", "(empty document)"));
            if (text.Length <= DocumentCap) return Task.FromResult(ToolResult.Ok($"read {text.Length} char(s)", text));

            var part = text[..DocumentCap];
            var next = part.Count(letter => letter == '\n') + 1;
            return Task.FromResult(ToolResult.Ok($"read {DocumentCap} of {text.Length} char(s)",
                part + $"\n(The document goes on: {units.Count} {unit}s in all — continue with read_{unit}s at start_{unit} {next}.)"));
        });

    private static IClientTool ReadUnits(WritingViewModel vm, string unit) => new DelegateClientTool(
        $"read_{unit}s",
        $"Read a stretch of the document's {unit}s, each after its 1-based number (reflects unsaved edits). get_context says which {unit}s are on screen.",
        [
            new ClientToolParameter($"start_{unit}", $"First {unit} to read (1-based).", Type: "number"),
            new ClientToolParameter("count", $"How many {unit}s to read (max {ReadCap}).", Required: false, Type: "number"),
        ],
        ToolSafety.SafeOperation,
        (args, _) =>
        {
            var units = vm.Units;
            var start = Math.Max(1, ToolArgs.Int(args, $"start_{unit}", 1));
            var count = Math.Clamp(ToolArgs.Int(args, "count", 200), 1, ReadCap);
            if (start > units.Count) return Task.FromResult(ToolResult.Error($"There is no {unit} {start}: the document has {units.Count}."));

            var end = Math.Min(units.Count, start + count - 1);

            var read = new StringBuilder();
            for (var index = start; index <= end; index++) read.Append(index.ToString(CultureInfo.InvariantCulture)).Append(": ").Append(units[index - 1]).Append('\n');

            read.Append(end < units.Count
                ? $"(The document has {units.Count} {unit}s; continue at start_{unit} {end + 1}.)"
                : $"(End of the document; {units.Count} {unit}s in all.)");
            return Task.FromResult(ToolResult.Ok($"read {unit}s {start}–{end}", read.ToString()));
        });

    private static IClientTool FindText(WritingViewModel vm, string unit) => new DelegateClientTool(
        "find_text",
        $"Find text or a regex in the document (reflects unsaved edits) and show the matches on the page. Returns the {unit} numbers they are in, each with its words.",
        [
            new ClientToolParameter("query", "Text or regular expression to find."),
            new ClientToolParameter("regex", "Treat the query as a regular expression.", Required: false, Type: "boolean"),
            new ClientToolParameter("case_sensitive", "Match case.", Required: false, Type: "boolean"),
            new ClientToolParameter("max_results", "Most matches to return (default 50).", Required: false, Type: "number"),
        ],
        ToolSafety.SafeOperation,
        async (args, ct) =>
        {
            var query = ToolArgs.Raw(args, "query", "q", "text");
            if (string.IsNullOrEmpty(query)) return ToolResult.Error("No query provided.");

            var regex = ToolArgs.Bool(args, "regex");
            var matchCase = ToolArgs.Bool(args, "case_sensitive");
            if (Pattern(query, regex, matchCase) is not { } pattern) return ToolResult.Error($"'{query}' is not a regular expression that can be read.");

            var most = Math.Clamp(ToolArgs.Int(args, "max_results", 50), 1, 500);
            var units = vm.Units;
            var found = new StringBuilder();
            var total = 0;

            for (var index = 0; index < units.Count; index++)
            {
                var matches = pattern.Matches(units[index]).Count;
                if (matches == 0) continue;

                if (total < most) found.Append($"{unit} {index + 1}: {units[index].Trim()}\n");
                total += matches;
            }

            await vm.SearchAsync(new SearchRequest(query, regex, matchCase), display: true, ct);

            return total == 0
                ? ToolResult.Ok($"no '{query}'", "Nothing matched.")
                : ToolResult.Ok($"found '{query}' {total} time(s)", $"{total} match(es):\n{found}");
        });

    private static IClientTool CopyVisibleText(WritingViewModel vm) => new DelegateClientTool(
        "copy_visible_text",
        "Copy the words of the document that are on screen to the clipboard.",
        [],
        ToolSafety.SafeOperation,
        async (_, _) => await vm.CopyShownAsync()
            ? ToolResult.Ok("copied", "Copied the words on screen to the clipboard.")
            : ToolResult.Error("clipboard busy", "Another application held the clipboard open, so nothing was copied.")) { OnScreenOnly = true };

    // ── Writing (approval-gated) ────────────────────────────────────────────

    private static IClientTool EditUnits(WritingViewModel vm, string unit) => new DelegateClientTool(
        $"edit_{unit}s",
        $"Replace {unit}s [start_{unit}, end_{unit}] (1-based, inclusive) with new text, each line of it a {unit}. Empty new_text deletes them; " +
        $"end_{unit} = start_{unit} - 1 inserts before start_{unit} (after the last {unit}, where start_{unit} is one past it)." +
        (vm.Format.Unit == WritingUnit.Paragraphs
            ? " The words are set as the first of those they replace, each new paragraph as the one it is written in; a table's row is never written over."
            : string.Empty),
        [
            new ClientToolParameter($"start_{unit}", $"First {unit} to replace (1-based).", Type: "number"),
            new ClientToolParameter($"end_{unit}", $"Last {unit} to replace (1-based, inclusive).", Type: "number"),
            new ClientToolParameter("new_text", $"What to write, a {unit} to a line.", Required: false),
        ],
        ToolSafety.RequiresApproval,
        async (args, _) =>
        {
            var start = ToolArgs.Int(args, $"start_{unit}", 1);
            var end = ToolArgs.Int(args, $"end_{unit}", start);
            // Raw, not Str: what is written is whitespace-significant.
            var text = ToolArgs.Raw(args, "new_text", "text", "content") ?? string.Empty;

            return await vm.WriteFromToolAsync(units => units.Written(start - 1, end - 1, text)) switch
            {
                ToolWriting.NotEditing => ToolResult.Error(WrittenElsewhere),
                ToolWriting.Unchanged => ToolResult.Error($"Nothing was written: {unit}s {start}–{end} are not there to write" +
                    (vm.Format.Unit == WritingUnit.Paragraphs ? ", or hold a table's row, which stays a table." : ".")),
                _ => ToolResult.Ok($"edited {unit}s {start}–{end}", $"Wrote {unit}s {start}–{end}. Unsaved — call save_file to persist."),
            };
        },
        parallelizable: false);

    private static IClientTool ReplaceInRange(WritingViewModel vm, string unit) => new DelegateClientTool(
        "replace_in_range",
        $"Find and replace within {unit}s [start_{unit}, end_{unit}] (1-based, inclusive), in the words as read (reflects unsaved edits). Returns how many were replaced.",
        [
            new ClientToolParameter($"start_{unit}", $"First {unit} of the range (1-based).", Type: "number"),
            new ClientToolParameter($"end_{unit}", $"Last {unit} of the range (1-based, inclusive).", Type: "number"),
            .. Replacing,
        ],
        ToolSafety.RequiresApproval,
        (args, _) => ReplaceAsync(vm, args, ToolArgs.Int(args, $"start_{unit}", 1) - 1, ToolArgs.Int(args, $"end_{unit}", int.MaxValue) - 1),
        parallelizable: false);

    private static IClientTool ReplaceAll(WritingViewModel vm) => new DelegateClientTool(
        "replace_all",
        "Find and replace across the whole document, in the words as read (reflects unsaved edits). Returns how many were replaced.",
        Replacing,
        ToolSafety.RequiresApproval,
        (args, _) => ReplaceAsync(vm, args, 0, int.MaxValue),
        parallelizable: false);

    private static IClientTool SetDocument(WritingViewModel vm) => new DelegateClientTool(
        "set_document",
        "Replace the whole document with new source. Unsaved until save_file.",
        [new ClientToolParameter("text", "The whole new source.")],
        ToolSafety.RequiresApproval,
        async (args, _) =>
        {
            var text = ToolArgs.Raw(args, "text", "content", "markdown") ?? string.Empty;

            return await vm.WriteFromToolAsync(_ => ContentChange.Write(0, vm.Source.Length, text)) == ToolWriting.NotEditing
                ? ToolResult.Error(WrittenElsewhere)
                : ToolResult.Ok("replaced document", "Replaced the whole document. Unsaved — call save_file to persist.");
        },
        parallelizable: false);

    private static IClientTool SaveFile(WritingViewModel vm) => new DelegateClientTool(
        "save_file",
        "Save the document to its file, with every edit written in it.",
        [],
        ToolSafety.RequiresApproval,
        async (_, _) =>
        {
            if (!await vm.SaveFromToolAsync()) return ToolResult.Ok("nothing to save", "There are no unsaved edits.");

            // A save that failed leaves the edits unsaved.
            return vm.IsDirty
                ? ToolResult.Error("save failed", "The save did not complete: the file may be read-only or in use by another program.")
                : ToolResult.Ok("saved", "Saved the file.");
        },
        parallelizable: false);

    private static IClientTool SetViewMode(WritingViewModel vm) => new DelegateClientTool(
        "set_view_mode",
        "Switch the page between the rendered view, written in as it is drawn, the split view and the raw source view.",
        [new ClientToolParameter("mode", "\"rendered\" (as drawn), \"split\" (source beside rendered) or \"source\" (raw).")],
        ToolSafety.SafeOperation,
        async (args, _) =>
        {
            var (mode, summary, said) = ReadMode(ToolArgs.Str(args, "mode", "view"));
            await vm.SetViewModeAsync(mode);
            return ToolResult.Ok(summary, said);
        });

    // ── Shared ──────────────────────────────────────────────────────────────

    /// <summary>What a find and replace takes.</summary>
    private static readonly IReadOnlyList<ClientToolParameter> Replacing =
    [
        new("find", "Text or regex to find."),
        new("replace", "What to write in its place (with regex, $1 is the first group).", Required: false),
        new("regex", "Treat 'find' as a regular expression.", Required: false, Type: "boolean"),
        new("case_sensitive", "Match case.", Required: false, Type: "boolean"),
    ];

    /// <summary>What is found from <paramref name="first"/> to <paramref name="last"/> replaced, through the page.</summary>
    private static async Task<ToolResult> ReplaceAsync(WritingViewModel vm, System.Text.Json.Nodes.JsonObject args, int first, int last)
    {
        // Raw, not Str: the spaces round what is found and what is written are part of it.
        var find = ToolArgs.Raw(args, "find", "pattern", "search");
        if (string.IsNullOrEmpty(find)) return ToolResult.Error("No 'find' provided.");

        var regex = ToolArgs.Bool(args, "regex");
        if (Pattern(find, regex, ToolArgs.Bool(args, "case_sensitive")) is not { } pattern) return ToolResult.Error($"'{find}' is not a regular expression that can be read.");

        // Without regex the replacement is the words themselves: a $ in it is a $.
        var replace = ToolArgs.Raw(args, "replace", "replacement", "to") ?? string.Empty;
        if (!regex) replace = replace.Replace("$", "$$", StringComparison.Ordinal);

        var count = 0;
        var outcome = await vm.WriteFromToolAsync(units =>
        {
            var (change, replaced) = units.Replaced(pattern, replace, first, last);
            count = replaced;
            return change;
        });

        return outcome == ToolWriting.NotEditing
            ? ToolResult.Error(WrittenElsewhere)
            : ToolResult.Ok($"replaced {count} occurrence(s)",
                count > 0 ? $"Replaced {count} occurrence(s). Unsaved — call save_file to persist." : "Nothing matched.");
    }

    /// <summary>What <paramref name="find"/> finds, as a pattern — or null where it is a regex that does not read.</summary>
    private static Regex? Pattern(string find, bool regex, bool matchCase)
    {
        try
        {
            return new Regex(regex ? find : Regex.Escape(find), (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads what the agent asked for as one of the three view modes, with the words for the answer. Anything it does not recognise is the
    /// rendered view — the mode a reader who said nothing would expect.
    /// </summary>
    private static (WritingViewMode Mode, string Summary, string Said) ReadMode(string? asked)
    {
        var want = asked ?? string.Empty;
        bool Says(string word) => want.StartsWith(word, StringComparison.OrdinalIgnoreCase);

        if (Says("source") || Says("raw"))
            return (WritingViewMode.Source, "showing source", "Switched to the raw source view.");

        if (Says("split") || Says("both") || Says("side"))
            return (WritingViewMode.Split, "showing split", "Switched to the split view - raw source on the left, rendered on the right.");

        return (WritingViewMode.Rendered, "showing rendered", "Switched to the rendered view.");
    }
}
