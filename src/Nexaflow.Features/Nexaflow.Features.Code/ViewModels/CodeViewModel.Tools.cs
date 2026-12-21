using System.IO;

using Nexaflow.Features.Code.ClientTools;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Syntax;

namespace Nexaflow.Features.Code.ViewModels;

/// <summary>
/// The page as the assistant sees it: what it is told of the file (<see cref="GetContext"/>), the tools it reads and writes the file with —
/// every write a single step to take back, approval-gated, and refused on a read-only file — and the preview the conversation shows of it.
/// </summary>
public sealed partial class CodeViewModel
{
    public string GetContext()
    {
        var name = string.IsNullOrEmpty(FileName) ? "Untitled" : FileName;
        var document = Document.Current;
        var sample = document.Length > 4000 ? document.Slice(0, 4000) + "\n…(truncated)" : document.ToString();
        var state = $"Encoding: {SelectedEncoding.Name}. Line endings: {SelectedEol.Name} (the text has {LineEndingLabel}). {LinesText}, {FileSizeText}."
                  + (IsDirty ? " Unsaved edits." : string.Empty)
                  + (IsReadOnlyMode ? $" Read-only: {ReadOnlyReason}" : string.Empty)
                  + (BannerVisible ? $" Notice: {BannerMessage}" : string.Empty);
        return $"Editing text file '{name}' at '{FilePath}'.\n{state}\n{sample}";
    }

    /// <summary>What a tool that reads the whole file answers for one read over its blocks: there is no whole of it to hand over.</summary>
    private static ToolResult TooLongToRead() =>
        ToolResult.Error("This file is too large to read whole. Search it for what you need instead.");

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Read / explore (auto-run) ──────────────────────────────────────────
        new DelegateClientTool(
            "get_editor_text",
            "Return the full current text of the open editor document.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(_code.WholeText() is { } text ? ToolResult.Ok("Read the editor contents.", text) : TooLongToRead())),

        new DelegateClientTool(
            "get_syntax_tree",
            "Return the tree-sitter parse tree (s-expression) of the current code document for structural understanding. Empty if the file has no code grammar.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (GrammarId is not { } grammar)
                    return Task.FromResult(ToolResult.Ok(string.Empty, "This file has no code grammar."));
                if (_code.WholeText() is not { } text) return Task.FromResult(TooLongToRead());
                using var highlighter = CodeHighlighter.TryCreate(grammar);
                var tree = highlighter?.GetParseTree(text);
                return Task.FromResult(ToolResult.Ok("Parsed the document.", tree ?? string.Empty));
            }),

        new DelegateClientTool(
            "list_declarations",
            "List the types and members this file declares, each with the ast_path that addresses it, its "
            + "kind and its line range. The way to find something to edit structurally — read this before "
            + "calling edit_declaration. Empty if the file has no code grammar.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (GrammarId is not { } grammar)
                    return Task.FromResult(ToolResult.Ok(string.Empty, "This file has no code grammar."));
                if (_code.WholeText() is not { } text) return Task.FromResult(TooLongToRead());

                var found = StructuralEdit.Declarations(grammar, text);
                if (found.Count == 0)
                    return Task.FromResult(ToolResult.Ok("none", "This file declares nothing the parser recognises."));

                var listing = string.Join("\n",
                    found.Select(d => $"{d.Line,5}-{d.EndLine,-5} {d.Kind,-11} {d.Name,-32} {d.AstPath}"));
                return Task.FromResult(ToolResult.Ok($"{found.Count} declaration(s)", listing));
            }),

        // ── Edit / save (approval-gated) — write in the live document ──
        new DelegateClientTool(
            "edit_declaration",
            "Change ONE declaration — replace it, delete it, change its signature without touching its body "
            + "(or the reverse), rename it, substitute text inside it, insert one beside it, append a member "
            + "to a type, or rewrite its doc comment. Prefer this over set_editor_text and replace_all: it "
            + "edits exactly the declaration named and nothing else, and it re-parses the result and refuses "
            + "rather than leaving the file broken. Do not worry about indentation or line endings — write "
            + "the replacement flush-left with \\n and it lands correctly indented with the file's own "
            + "endings. Get ast_path from list_declarations — and if the file has changed since you listed "
            + "it, a path that has moved is re-found by name rather than refused, so an older listing is "
            + "usually still fine.",
            [
                new ClientToolParameter("ast_path",
                    "Which declaration, from list_declarations (e.g. 'T:C/M:Add'). Not needed for 'import'.",
                    Required: false),
                new ClientToolParameter("op",
                    "replace | delete | signature | body | rename | insert_before | insert_after | append | "
                  + "doc | substitute | import. 'append' targets a type and adds a member at the end of its "
                  + "body; 'signature' and 'body' each leave the other half byte-for-byte unchanged; "
                  + "'import' adds a using/import where the file already keeps them (pass it in 'text')."),
                new ClientToolParameter("text", "The new code — or, for 'substitute', the replacement. Not needed for 'delete'.", Required: false),
                new ClientToolParameter("to", "The new name, for 'rename'.", Required: false),
                new ClientToolParameter("at",
                    "For an XML-family file (.xaml .xml .props .csproj …), instead of ast_path: an XPath naming the one "
                  + "element to edit - /a/b, //b, [n], [@attr], [@attr='v'], [child].", Required: false),
                new ClientToolParameter("name", "The attribute, for 'set_attribute' and 'remove_attribute'.", Required: false),
                new ClientToolParameter("find",
                    "For 'substitute': the text to find, searched only INSIDE this declaration. Literal "
                  + "unless find_is_regex, and refused unless it matches exactly once — use it to change one "
                  + "line without restating the whole method. Indentation need not match: paste the fragment "
                  + "as you read it, or flush-left, and it will still be found. If it is not there, the "
                  + "refusal names the declaration that does contain it.", Required: false),
                new ClientToolParameter("find_is_regex", "Treat 'find' as a regular expression.", Required: false, Type: "boolean"),
                new ClientToolParameter("all_occurrences", "Allow 'find' to match more than once.", Required: false, Type: "boolean"),
                new ClientToolParameter("with_trivia", "For 'replace', also replace the doc comment above it.", Required: false, Type: "boolean"),
                new ClientToolParameter("expect",
                    "Refuse unless the declaration currently contains this text. Worth passing when editing "
                  + "an overload (an ast_path with #N) after an earlier edit added or removed one, since #N "
                  + "is a position and the others will have renumbered.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            (args, _) =>
            {
                if (IsReadOnlyMode || _code.WholeText() is not { } source) return Task.FromResult(ToolResult.Error("This file can't be edited."));
                if (GrammarId is not { } grammar)
                    return Task.FromResult(ToolResult.Error(
                        "This file has no code grammar, so it has no declarations to edit structurally. Use "
                      + "replace_all or set_editor_text."));

                if (ParseEditOp(ToolArgs.Str(args, "op", "operation")) is not { } op)
                    return Task.FromResult(ToolResult.Error(
                        $"Unknown 'op' '{ToolArgs.Str(args, "op", "operation")}'. Expected replace, delete, "
                      + "signature, body, rename, insert_before, insert_after, append, doc, substitute, import, set_attribute or "
                      + "remove_attribute."));

                // 'import' is the one op that belongs to the file rather than to a declaration, so it is the
                // one that needs no ast_path.
                var path = ToolArgs.Str(args, "ast_path", "path", "declaration");
                var at   = ToolArgs.Str(args, "at");
                if (!string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(at))
                    return Task.FromResult(ToolResult.Error("Give 'ast_path' or 'at', not both - each names the element on its own."));
                if (op is not StructuralEdit.Op.Import && string.IsNullOrEmpty(path) && string.IsNullOrEmpty(at))
                    return Task.FromResult(ToolResult.Error("No 'ast_path' provided — call list_declarations first."));

                var options = new StructuralEdit.Options(
                    ToolArgs.Bool(args, "with_trivia"),
                    ToolArgs.Str(args, "expect"),
                    ToolArgs.Raw(args, "find"),
                    ToolArgs.Bool(args, "find_is_regex"),
                    ToolArgs.Bool(args, "all_occurrences"),
                    At: at,
                    Attribute: ToolArgs.Str(args, "name", "attribute"));

                // Raw, not Str: replacement code is whitespace-significant, and trimming it would silently
                // reflow whatever the caller wrote.
                var text   = ToolArgs.Raw(args, "text", "content", "new_text");
                var result = op is StructuralEdit.Op.Import
                    ? StructuralEdit.AddImport(grammar, source, text ?? "")
                    : !string.IsNullOrEmpty(at)
                        ? StructuralEdit.ApplyAt(grammar, source, op, text, options, ToolArgs.Str(args, "to"))
                        : StructuralEdit.Apply(grammar, source, path!, op, text, options, ToolArgs.Str(args, "to"));

                if (!result.Ok || result.Change is not { } change)
                    return Task.FromResult(ToolResult.Error(result.Message));

                // One write rather than the whole document again: a single step to take back, and the caret and
                // the page stay where they were.
                _code.Write(change.Offset, change.Length, change.Inserted);

                var report = string.Join("\n",
                    [$"--- line {result.Hunk!.Line}",
                     .. result.Hunk.Removed.Select(l => "- " + l),
                     .. result.Hunk.Added.Select(l => "+ " + l),
                     .. result.Notes.Select(n => "note: " + n),
                     "Unsaved — call save_file to persist."]);
                return Task.FromResult(ToolResult.Ok(result.Message, report));
            }),

        new DelegateClientTool(
            "set_editor_text",
            "Replace the entire document with new text (read it first with get_editor_text). Unsaved — call save_file to persist.",
            [new ClientToolParameter("text", "The full new document text.")],
            ToolSafety.RequiresApproval,
            (args, _) =>
            {
                if (IsReadOnlyMode) return Task.FromResult(ToolResult.Error("This file can't be edited."));
                _code.WriteAll(ToolArgs.Raw(args, "text", "content", "new_text") ?? string.Empty);
                return Task.FromResult(ToolResult.Ok("document replaced",
                    $"Replaced the document ({Document.Current.LineCount} lines). Unsaved — call save_file to persist."));
            }),

        new DelegateClientTool(
            "replace_all",
            "Find and replace across the whole document (set regex=true for a regular expression). Returns the number replaced. Unsaved — call save_file.",
            [
                new ClientToolParameter("find", "Text or regex to find."),
                new ClientToolParameter("replace", "Replacement text.", Required: false),
                new ClientToolParameter("regex", "Treat 'find' as a regular expression.", Required: false, Type: "boolean"),
                new ClientToolParameter("case_sensitive", "Match case.", Required: false, Type: "boolean"),
            ],
            ToolSafety.RequiresApproval,
            (args, _) =>
            {
                if (IsReadOnlyMode || !_code.IsWhole) return Task.FromResult(ToolResult.Error("This file can't be edited."));
                var find = ToolArgs.Raw(args, "find", "pattern", "search");
                if (string.IsNullOrEmpty(find)) return Task.FromResult(ToolResult.Error("No 'find' provided."));
                var replacement = ToolArgs.Raw(args, "replace", "replacement", "to") ?? string.Empty;
                try
                {
                    var count = _code.ReplaceEvery(find, replacement, ToolArgs.Bool(args, "regex"), ToolArgs.Bool(args, "case_sensitive"));
                    return Task.FromResult(ToolResult.Ok($"replaced {count}",
                        $"Replaced {count} occurrence(s). Unsaved — call save_file to persist."));
                }
                catch (ArgumentException ex) { return Task.FromResult(ToolResult.Error($"Invalid regex: {ex.Message}")); }
            }),

        new DelegateClientTool(
            "save_file",
            "Save the document to disk (encoding/EOL-aware).",
            [],
            ToolSafety.RequiresApproval,
            async (_, _) =>
            {
                if (IsReadOnlyMode) return ToolResult.Error("This file can't be edited.");
                if (!IsDirty) return ToolResult.Ok("nothing to save", "There are no unsaved edits.");
                await SaveCommand.ExecuteAsync(null);
                return IsDirty
                    ? ToolResult.Error("save failed", "The save did not complete; the file may be read-only or in use.")
                        : ToolResult.Ok("saved", $"Saved {FileName}.");
                }),

            // ── How the page shows the file, and the text commands (CodeViewTools) ──
            .. CodeViewTools.For(this),
    ];

    private static StructuralEdit.Op? ParseEditOp(string? op) =>
        op?.Replace('-', '_').ToLowerInvariant() switch
        {
            "replace"       => StructuralEdit.Op.Replace,
            "delete"        => StructuralEdit.Op.Delete,
            "signature"     => StructuralEdit.Op.Signature,
            "body"          => StructuralEdit.Op.Body,
            "rename"        => StructuralEdit.Op.Rename,
            "insert_before" => StructuralEdit.Op.InsertBefore,
            "insert_after"  => StructuralEdit.Op.InsertAfter,
            "append"        => StructuralEdit.Op.Append,
            "doc"           => StructuralEdit.Op.Doc,
            "substitute" or "sub" => StructuralEdit.Op.Substitute,
            "import" or "using"   => StructuralEdit.Op.Import,
            "set_attribute" or "set_attr"       => StructuralEdit.Op.SetAttribute,
            "remove_attribute" or "remove_attr" => StructuralEdit.Op.RemoveAttribute,
            _               => null,
        };

    public IContext? GetContextObject()
    {
        if (string.IsNullOrEmpty(FilePath)) return null;
        var dir = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrEmpty(dir)) return null;
        return new FileSystemContext { RootPath = dir, CurrentPath = dir, SelectedItems = [FilePath] };
    }

    /// <summary>Held until the initial load finishes, so the AI never sees an empty pre-load document.</summary>
    public bool IsContextReady => IsLoaded;

    /// <summary>The file this editor's tools act within — disambiguates two editor tabs on different files
    /// pinned into one conversation (so their identically-named tools don't collapse first-wins).</summary>
    public string? GetSecurityContext() => string.IsNullOrEmpty(FilePath) ? null : FilePath;

    /// <summary>The file this editor shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    /// <summary>A compact, read-only preview for the conversation context panel — file name, a meta line, and a
    /// capped monospace snippet. Built fresh each time; it never re-hosts the live editor.</summary>
    public object CreateContextPreview()
    {
        var meta = $"{LineCount:N0} line{(LineCount == 1 ? "" : "s")} · {SelectedEncoding.Name}"
                 + (IsDirty ? " · unsaved edits" : string.Empty)
                 + (IsReadOnlyMode ? " · read-only" : string.Empty);
        const int cap = 8000;
        var document = Document.Current;
        var body = document.Length > cap ? document.Slice(0, cap) + "\n… (preview truncated)" : document.ToString();
        return new TextContextPreview(meta, body);
    }
}
