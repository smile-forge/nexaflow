using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text;

namespace Nexaflow.Syntax;

/// <summary>
/// Edits to one declaration, addressed by what it <i>is</i> rather than by which lines it happens to occupy —
/// replace a method, delete it, change its signature without touching its body, rename it, substitute text
/// inside it, insert one beside it.
/// <para>
/// Every operation re-resolves the declaration in the text it is given, requires the parser to agree that the
/// declaration named is still there, works at the offsets the parse reports, and re-parses the result before
/// handing it back — refusing if the file would no longer parse, or if the half that was meant to stay put
/// moved. Nothing counts a brace and nothing finds a declaration with a regular expression.
/// </para>
/// <para>
/// This knows nothing about the knowledge graph or about files: it takes source text and gives source text
/// back. That is what lets the same operations serve an editor working on the buffer in front of it, a
/// headless CLI addressing a node id, and the assistant doing either.
/// </para>
/// </summary>
public static partial class StructuralEdit
{
    public enum Op
    {
        /// <summary>Replace the whole declaration.</summary>
        Replace,
        /// <summary>Remove the declaration and the doc comments/attributes attached above it.</summary>
        Delete,
        /// <summary>Replace everything up to the body, leaving the body byte-for-byte as it was.</summary>
        Signature,
        /// <summary>Replace the body, leaving the signature byte-for-byte as it was.</summary>
        Body,
        /// <summary>Rename the declaration itself.</summary>
        Rename,
        /// <summary>Insert a new declaration above this one.</summary>
        InsertBefore,
        /// <summary>Insert a new declaration below this one.</summary>
        InsertAfter,
        /// <summary>Insert a new member at the end of this type's body.</summary>
        Append,
        /// <summary>Replace (or add) the doc comment above the declaration.</summary>
        Doc,
        /// <summary>Replace text <i>inside</i> the declaration — a find-and-replace that cannot escape it.</summary>
        Substitute,
        /// <summary>Add an import to the file. File-level: see <see cref="AddImport"/>, which is what
        /// implements it — this member exists so a caller with one <c>op</c> parameter can ask for it.</summary>
        Import,
        /// <summary>Set an attribute of an XML element (<see cref="Options.Attribute"/>), adding it if absent.</summary>
        SetAttribute,
        /// <summary>Remove an attribute of an XML element (<see cref="Options.Attribute"/>).</summary>
        RemoveAttribute,
    }

    /// <param name="WithTrivia">For <see cref="Op.Replace"/>, also replace the attached doc comments and
    /// attributes. Off by default, so replacing a method keeps the documentation written for it.</param>
    /// <param name="Expect">Refuse unless the declaration's current text contains this. A caller that has
    /// just read the block can pin the edit to what it saw.</param>
    /// <param name="Find">For <see cref="Op.Substitute"/>, the text to find.</param>
    /// <param name="FindIsRegex">Treat <paramref name="Find"/> as a regular expression. Off by default:
    /// literal is what a caller replacing a fragment of code almost always means, and a stray <c>.</c> or
    /// <c>(</c> in that fragment silently matching something else is the whole hazard of doing this with sed.</param>
    /// <param name="AllOccurrences">Allow more than one match. Off by default, so an ambiguous substitution
    /// is an error rather than a silent multi-edit.</param>
    /// <param name="At">An element path (<see cref="XmlPath"/>) naming the element of an XML file to edit — see
    /// <see cref="ApplyAt"/>.</param>
    /// <param name="Attribute">For <see cref="Op.SetAttribute"/> and <see cref="Op.RemoveAttribute"/>, the
    /// attribute's name.</param>
    public sealed record Options(bool WithTrivia = false, string? Expect = null, string? Find = null,
                                 bool FindIsRegex = false, bool AllOccurrences = false, string? At = null,
                                 string? Attribute = null);

    /// <summary>The changed region, for display.</summary>
    public sealed record Hunk(int Line, IReadOnlyList<string> Removed, IReadOnlyList<string> Added);

    /// <summary>
    /// The edit as a single splice: replace <paramref name="Length"/> characters at
    /// <paramref name="Offset"/> with <paramref name="Inserted"/>.
    /// <para>
    /// A live editor needs this rather than the whole new document. Assigning the full text back would work,
    /// but it collapses the undo stack into "everything changed", moves the caret to the top and re-renders
    /// the file; a minimal splice is one undo step, leaves the caret where it was, and only redraws the lines
    /// that moved.
    /// </para>
    /// </summary>
    public sealed record TextChange(int Offset, int Length, string Inserted);

    /// <summary>One declaration the text contains, and the path that addresses it.</summary>
    public sealed record Declaration(string Name, string Kind, string AstPath, int Line, int EndLine);

    public sealed record Result(bool Ok, string Message, string? NewText, Hunk? Hunk,
                                IReadOnlyList<string> Notes, TextChange? Change = null)
    {
        public static Result Fail(string message) => new(false, message, null, null, []);
    }

    /// <summary>
    /// Every type and member the text declares, in document order — the addressing table for a caller with
    /// no knowledge graph to look node ids up in, which is any editor working on the buffer in front of it.
    /// </summary>
    public static IReadOnlyList<Declaration> Declarations(string grammarId, string source)
    {
        if (string.IsNullOrEmpty(grammarId) || string.IsNullOrEmpty(source)) return [];
        return DeclarationsIn(new CodeStructureExtractor().Extract(grammarId, source));
    }

    private static IReadOnlyList<Declaration> DeclarationsIn(CodeOutline outline)
    {
        var found = new List<Declaration>();
        foreach (var type in outline.Types)
        {
            found.Add(new Declaration(type.Name, type.Kind.ToString(), type.AstPath, type.Line, type.EndLine));
            foreach (var member in type.Members)
                found.Add(new Declaration(member.Name, member.Kind.ToString(), member.AstPath,
                                          member.Line, member.EndLine));
        }
        foreach (var member in outline.TopLevel)
            found.Add(new Declaration(member.Name, member.Kind.ToString(), member.AstPath,
                                      member.Line, member.EndLine));

        return [.. found.OrderBy(d => d.Line).ThenBy(d => d.AstPath, StringComparer.Ordinal)];
    }

    /// <summary>
    /// A substitution over the whole file rather than one declaration — for the things that are not inside a
    /// declaration at all: a namespace or package statement, a file-level attribute, a licence header.
    /// <para>
    /// Declaration scope is the better default and stays the default, because it is what stops a common
    /// identifier being rewritten somewhere you did not mean. But refusing to go wider leaves the caller with
    /// nothing for "rename the namespace this file declares", and the answer to that should not be a hand
    /// edit. The rest of the guarantees are unchanged: literal unless asked otherwise, refused unless it
    /// matches exactly once, and the result has to parse.
    /// </para>
    /// </summary>
    public static Result SubstituteInFile(string grammarId, string source, string? replacement, Options options)
    {
        if (string.IsNullOrEmpty(grammarId))
            return Result.Fail("No tree-sitter grammar covers this file, so an edit cannot be verified.");

        var notes = new List<string>();
        var whole = new DeclarationAnchor("file", 0, source.Length, 0, null, null, null, null, null, null);

        var (text, error) = Substitute(grammarId, source, whole, replacement, options,
                                       SourceText.Of(source).Newline, "", notes);
        if (error is { } why) return Result.Fail(why);

        var anchors = new DeclarationAnchors();
        if (anchors.ParsesCleanly(grammarId, source) && !anchors.ParsesCleanly(grammarId, text!))
            return Result.Fail(Unparseable("The edit", grammarId, text!, anchors));

        return new Result(true, "substitute in the file", text, HunkOf(source, text!), notes,
                          ChangeOf(source, text!));
    }

    /// <summary>
    /// A substitution in a file no grammar covers — prose, a list, a config file.
    /// <para>
    /// The same matching as <see cref="SubstituteInFile"/>: literal unless asked otherwise, refused unless it
    /// matches exactly once, indentation set aside when the exact text is not there. What it cannot give is the
    /// parse afterwards, because there is no grammar to ask — and text has no shape an edit could break, so there
    /// is nothing a parse would have caught.
    /// </para>
    /// <para>
    /// A separate entry rather than <see cref="SubstituteInFile"/> taking a missing grammar, so that "no grammar"
    /// stays a refusal everywhere a grammar is what is being relied on. Whether a file is text at all is the
    /// caller's to decide: this is handed characters and cannot tell what they were read from.
    /// </para>
    /// </summary>
    public static Result SubstituteInText(string source, string? replacement, Options options)
    {
        var notes = new List<string>();
        var whole = new DeclarationAnchor("file", 0, source.Length, 0, null, null, null, null, null, null);

        var (text, error) = Substitute("", source, whole, replacement, options,
                                       SourceText.Of(source).Newline, "", notes);
        if (error is { } why) return Result.Fail(why);

        return new Result(true, "substitute in the file", text, HunkOf(source, text!), notes,
                          ChangeOf(source, text!));
    }

    /// <summary>
    /// Adds an import (a <c>using</c>, an <c>import</c>, a <c>#include</c>) in the place the file already
    /// keeps them: after the last one, or — when there are none — above the first declaration but below any
    /// header comment, so a licence block stays at the top.
    /// <para>
    /// This is file-level rather than declaration-level, which is why it is not one of the
    /// <see cref="Op"/>s. Reaching it through <see cref="Op.InsertBefore"/> on the first declaration was
    /// possible and wrong: in a file with a file-scoped namespace it put the <c>using</c> underneath the
    /// <c>namespace</c>, which compiles and looks like a mistake.
    /// </para>
    /// </summary>
    public static Result AddImport(string grammarId, string source, string importText)
    {
        if (string.IsNullOrEmpty(grammarId))
            return Result.Fail("No tree-sitter grammar covers this file, so an import cannot be placed.");
        if (importText is not { Length: > 0 })
            return Result.Fail("The import to add is required.");

        var wanted = importText.Trim();
        // Against the imports the parse finds, not the lines of the file: C# held in a string, a using in a comment, are not.
        if (new DeclarationAnchors().Imports(grammarId, source).Any(held => SameImport(held, wanted)))
            return Result.Fail($"{Quote(wanted)} is already imported.");

        var (lastImportEnd, firstDeclaration) = new DeclarationAnchors().ImportRegion(grammarId, source);
        var shape   = SourceText.Of(source);
        var newline = shape.Newline;

        int at;
        string trailing;
        if (SortedPlace(grammarId, source, wanted) is { } sorted)
        {
            at       = sorted;
            trailing = "";                    // it joins an existing block, in the order that block already keeps
        }
        else if (lastImportEnd is { } end)
        {
            at       = Math.Min(LineEndInclusive(source, end) + 1, source.Length);
            trailing = "";                    // it joins an existing block; no blank line inside one
        }
        else if (firstDeclaration is { } first)
        {
            at       = LineStart(source, first);
            trailing = newline;               // starting a block, so separate it from what follows
        }
        else
        {
            at       = 0;
            trailing = newline;
        }

        var updated = source[..at] + Block(wanted, IndentAt(source, at), newline) + newline + trailing
                    + source[at..];

        var anchors = new DeclarationAnchors();
        if (anchors.ParsesCleanly(grammarId, source) && !anchors.ParsesCleanly(grammarId, updated))
            return Result.Fail(Unparseable("Adding that import", grammarId, updated, anchors));

        return new Result(true, $"import {wanted}", updated, HunkOf(source, updated), [],
                          ChangeOf(source, updated));
    }

    /// <summary>Two imports that differ only in spacing are the same import.</summary>
    private static bool SameImport(string a, string b) =>
        string.Equals(Regex.Replace(a, @"\s+", " "), Regex.Replace(b, @"\s+", " "), StringComparison.Ordinal);

    /// <summary>
    /// Where <paramref name="wanted"/> goes to keep a block of imports in the order it is already in — alphabetical, or
    /// alphabetical with <c>System</c> first, as C# files are kept — or null when the block keeps no order to follow, or the
    /// import is not one plain kind with the rest. Added at the end, <c>using System.Windows.Automation.Peers;</c> landed
    /// after <c>using System.Windows.Media;</c>, and the next edit was a reorder.
    /// </summary>
    private static int? SortedPlace(string grammarId, string source, string wanted)
    {
        static bool Plain(string import) =>
            import.StartsWith("using ", StringComparison.Ordinal) && !import.Contains('=') && !import.StartsWith("using static ", StringComparison.Ordinal)
            && !import.StartsWith("global using", StringComparison.Ordinal);

        var imports = new DeclarationAnchors().Imports(grammarId, source);
        if (imports.Count < 2 || !Plain(wanted) || !imports.All(Plain)) return null;

        static string Key(string import) => import["using ".Length..].TrimEnd(';').Trim();
        static int SystemFirst(string a, string b)
        {
            static bool IsSystem(string n) => n == "System" || n.StartsWith("System.", StringComparison.Ordinal);
            var (sa, sb) = (IsSystem(a), IsSystem(b));
            return sa != sb ? (sa ? -1 : 1) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }
        static int Alphabetical(string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

        var keys = imports.Select(Key).ToList();
        Comparison<string>? order = keys.Zip(keys.Skip(1)).All(p => SystemFirst(p.First, p.Second) <= 0) ? SystemFirst
                                  : keys.Zip(keys.Skip(1)).All(p => Alphabetical(p.First, p.Second) <= 0) ? Alphabetical
                                  : null;
        if (order is null) return null;

        var before = imports.FirstOrDefault(i => order(Key(wanted), Key(i)) < 0);
        if (before is null) return null;   // it sorts last: the end of the block is already the place

        var lineAt = source.IndexOf(before, StringComparison.Ordinal);
        return lineAt < 0 ? null : LineStart(source, lineAt);
    }

    /// <summary>
    /// The same edit, for a caller addressing a declaration by path alone. The name to verify against is
    /// taken from this very parse, which is right when the text in hand <i>is</i> the source of truth — an
    /// open editor has no stale record to catch out, unlike a graph built from another checkout.
    /// </summary>
    public static Result Apply(string grammarId, string source, string astPath, Op op, string? text,
                               Options? options = null, string? renameTo = null)
    {
        var declarations = Declarations(grammarId, source);

        if (declarations.FirstOrDefault(d => d.AstPath == astPath) is { } named)
            return Apply(grammarId, source, astPath, named.Name, op, text, options, renameTo);

        // The path is out of date — the caller listed the file, then changed it, and is working from the
        // older listing. The last segment still says what it meant, so recover from that instead of sending
        // it back to re-list for a name it has already told us.
        if (NameInPath(astPath) is not { Length: > 0 } wanted)
            return Result.Fail($"'{astPath}' does not name a declaration in this file. List them first.");

        var candidates = declarations.Where(d => d.Name == wanted).ToList();

        if (candidates.Count == 1)
            return Apply(grammarId, source, candidates[0].AstPath, wanted, op, text, options, renameTo);

        if (candidates.Count > 1)
            return Result.Fail(
                $"'{astPath}' no longer resolves and '{wanted}' is declared {candidates.Count} times here "
              + $"({string.Join(", ", candidates.Select(d => d.AstPath))}) — name one of those.");

        return Result.Fail(
            $"Nothing named '{wanted}' is declared in this file.{ConstructorHint(wanted)} "
          + "List the declarations to see what is there now.");
    }

    /// <summary>
    /// The declared name an AST path ends in — <c>Add</c> for <c>T:C/M:Add#1</c>. The path is
    /// <c>&lt;kind&gt;:&lt;name&gt;</c> segments with an overload position on the last one, and the name is
    /// the part of it that survives the file being edited.
    /// </summary>
    /// <summary>
    /// A nudge for the one name that is guessed wrong from habit. IL calls a constructor <c>.ctor</c> and
    /// the JVM calls it <c>&lt;init&gt;</c>; an AST path names it after its type, because that is what the
    /// source says.
    /// </summary>
    private static string ConstructorHint(string name) =>
        name is ".ctor" or "ctor" or "<init>" or ".cctor"
            ? " A constructor is addressed by its type's own name — M:TypeName, not M:.ctor."
            : "";

    public static string? NameInPath(string astPath)
    {
        if (string.IsNullOrEmpty(astPath)) return null;

        var last  = astPath.Split('/')[^1];
        var colon = last.IndexOf(':');
        var name  = colon >= 0 ? last[(colon + 1)..] : last;
        var hash  = name.IndexOf('#');
        return hash >= 0 ? name[..hash] : name;
    }

    /// <summary>
    /// Works out the edited text and proves it, returning the result rather than writing anything.
    /// </summary>
    /// <param name="astPath">The declaration's structure-keyed path (see <see cref="CodeStructureExtractor"/>).</param>
    /// <param name="expectedName">What the caller believes the declaration is called. Checked against the
    /// parse — the edit is refused on a disagreement rather than proceeding on position alone.</param>
    /// <param name="text">Replacement/insertion text. Ignored by <see cref="Op.Delete"/>.</param>
    /// <param name="renameTo">The new name, for <see cref="Op.Rename"/>.</param>
    public static Result Apply(string grammarId, string source, string astPath, string expectedName,
                               Op op, string? text, Options? options = null, string? renameTo = null)
    {
        var o = options ?? new Options();

        if (string.IsNullOrEmpty(grammarId))
            return Result.Fail("No tree-sitter grammar covers this file, so an edit cannot be verified.");

        if (op is Op.SetAttribute or Op.RemoveAttribute && !TreeSitterLanguages.IsXml(grammarId))
            return Result.Fail($"Attributes belong to XML elements, and this file parses as {grammarId}.");
        if (o.At is { Length: > 0 })
            return Result.Fail("An element path (--at) finds the element itself, so it goes with a file: id - this id "
                             + "already names a declaration.");

        var notes     = new List<string>();
        var extractor = new CodeStructureExtractor();
        if (Resolve(grammarId, source, ref astPath, expectedName, extractor, notes, out var span) is { } unresolved)
            return Result.Fail(unresolved);

        // An XML element's identity is an attribute's value, not a name the grammar marks, so it is found by the
        // walk that gave out its id rather than by the name field every other language is found by.
        if (TreeSitterLanguages.IsXml(grammarId))
            return ApplyXml(grammarId, source, astPath, expectedName, op, text, o, renameTo, notes);

        var anchors = new DeclarationAnchors();
        var anchor  = anchors.Find(grammarId, source, expectedName, span.Line, span.EndLine);
        if (anchor is null)
            return Result.Fail(
                $"The parser found no declaration named '{expectedName}' at line {span.Line}. Refusing to edit "
              + "on position alone.");

        var declaration = source[anchor.Start..anchor.End];
        if (o.Expect is { Length: > 0 } expect && !declaration.Contains(expect, StringComparison.Ordinal))
            return Result.Fail($"The declaration at line {span.Line} does not contain the expected text {Quote(expect)}.");

        if (WholeFileGivenToDeclarationEdit(grammarId, op, text) is { } misuse) return Result.Fail(misuse);

        var shape   = SourceText.Of(source);
        var newline = shape.Newline;
        var indent  = IndentAt(source, anchor.Start);

        var edit = op switch
        {
            Op.Replace      => Replace(source, anchor, text, indent, newline, o.WithTrivia, grammarId, notes),
            Op.Delete       => Delete(source, anchor),
            Op.Signature    => Signature(source, anchor, text, indent, newline, grammarId, notes),
            Op.Body         => Body(source, anchor, text, indent, newline),
            Op.Rename       => Rename(source, anchor, renameTo),
            Op.InsertBefore => InsertBefore(source, anchor, text, indent, newline),
            Op.InsertAfter  => InsertAfter(source, anchor, text, indent, newline),
            Op.Append       => Append(source, anchor, text, indent, newline, shape),
            Op.Doc          => Doc(source, anchor, text, indent, newline),
            Op.Substitute   => Substitute(grammarId, source, anchor, text, o, newline, astPath, notes),
            Op.Import       => (null, "An import belongs to the file, not to a declaration — call AddImport."),
            _               => (Text: (string?)null, Error: $"Unsupported operation {op}."),
        };

        if (edit.Error is { } error) return Result.Fail(error);
        var updated = edit.Text!;

        if (Verify(grammarId, updated, source, astPath, op, expectedName, renameTo, anchor, extractor, anchors)
            is { } problem)
            return Result.Fail(problem);

        // A `#N` in an ast path is an overload's POSITION among its same-named siblings, so removing or
        // adding one silently renumbers the rest. A caller working from a listing it took before this edit
        // would then aim `#1` at what used to be `#2` — the one way a sequence of edits to one file can go
        // wrong without anything refusing, since the name check still passes. Say so rather than assume the
        // caller knows the path format.
        // Counted rather than assumed from the op: an insert beside an overload that is not itself one renumbers nothing,
        // and saying it did taught the note to be ignored.
        if (astPath.Contains('#', StringComparison.Ordinal)
            && Declarations(grammarId, source).Count(d => d.Name == expectedName)
               != Declarations(grammarId, updated).Count(d => d.Name == expectedName))
            notes.Add($"'{expectedName}' is overloaded, and the #N in an ast path is its position among the "
                    + "overloads — this edit renumbers the others. List the declarations again before making "
                    + "further edits to this file.");

        if (op is Op.Replace or Op.Substitute && extractor.ResolveSpan(grammarId, updated, astPath) is null)
            notes.Add($"'{astPath}' no longer resolves after the edit — the declaration was renamed or "
                    + "restructured, so anything holding that path will need to re-resolve it.");

        return new Result(true, $"{Describe(op)} {expectedName}", updated, HunkOf(source, updated), notes,
                          ChangeOf(source, updated));
    }

    /// <summary>
    /// Where the declaration <paramref name="astPath"/> names sits in <paramref name="source"/>: its line span, and the
    /// path it was actually found at. Returns why it could not be found, or null.
    /// <para>
    /// A recorded path that no longer resolves is ordinary rather than a failure — the declaration moved between types,
    /// or its container was renamed, and the record came from a checkout that is not this text. The NAME is the durable
    /// half of the record, so it is re-found by that, and the path updated and noted. What is never guessed is which of
    /// several same-named declarations was meant.
    /// </para>
    /// </summary>
    private static string? Resolve(string grammarId, string source, ref string astPath, string expectedName,
                                   CodeStructureExtractor extractor, List<string> notes, out (int Line, int EndLine) span)
    {
        span = default;
        if (extractor.ResolveSpan(grammarId, source, astPath) is { } resolved)
        {
            span = resolved;
            return null;
        }

        var candidates = Declarations(grammarId, source).Where(d => d.Name == expectedName).ToList();

        if (candidates.Count == 0)
            return $"Nothing named '{expectedName}' is declared in this file.{ConstructorHint(expectedName)} "
                 + "It has been renamed or removed. List the declarations to see what is there now.";

        if (candidates.Count > 1)
            return $"'{astPath}' no longer resolves and '{expectedName}' is declared {candidates.Count} "
                 + $"times here ({string.Join(", ", candidates.Select(d => d.AstPath))}) — name one of those.";

        notes.Add($"'{astPath}' had moved; '{expectedName}' was re-found at '{candidates[0].AstPath}' "
                + "and edited there.");
        astPath = candidates[0].AstPath;
        span    = (candidates[0].Line, candidates[0].EndLine);
        return null;
    }

    /// <summary>
    /// The edit expressed as one splice, found by trimming the common prefix and suffix. Derived from the
    /// two texts rather than tracked through the operations, so it cannot disagree with what actually
    /// changed however the operation got there.
    /// </summary>
    private static TextChange ChangeOf(string before, string after)
    {
        var max = Math.Min(before.Length, after.Length);

        var prefix = 0;
        while (prefix < max && before[prefix] == after[prefix]) prefix++;

        var suffix = 0;
        while (suffix < max - prefix
               && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;

        return new TextChange(prefix, before.Length - suffix - prefix,
                              after[prefix..(after.Length - suffix)]);
    }

    // ── The operations ──────────────────────────────────────────────────────

    private static (string? Text, string? Error) Replace(string src, DeclarationAnchor a, string? text,
                                                         string indent, string newline, bool withTrivia,
                                                         string grammarId, List<string> notes)
    {
        if (text is null) return (null, "Replacement text is required.");

        // Keeping the old doc comment is right when the replacement has none — that is what "you needn't
        // supply one" means. When the replacement DOES open with one, keeping the old one too produces two,
        // which is never what was meant and compiles fine, so only reading the file catches it.
        var bringsOwnDoc = !withTrivia && a.TriviaStart < a.Start && OpensWithComment(grammarId, text);
        if (bringsOwnDoc && SummaryKept(src, a, text, newline) is { } merged)
        {
            // …except a doc comment with no summary in it, which is adding a <param> or a <remarks> to the one that is there,
            // not replacing it. Taken whole, it deleted the summary every time, and nothing refused.
            text = merged;
            notes.Add("the replacement's doc comment had no <summary>, so the existing one was kept above it.");
        }
        else if (bringsOwnDoc)
            notes.Add("the replacement opens with a comment, so it replaced the existing doc comment rather "
                    + "than being added above it.");

        var replaceTrivia = withTrivia || bringsOwnDoc;
        var from = replaceTrivia ? LineStart(src, a.TriviaStart) : a.Start;
        return (Splice(src, from, a.End, Block(text, indent, newline, indentFirst: replaceTrivia)), null);
    }

    /// <summary>
    /// The replacement with the declaration's existing <c>&lt;summary&gt;</c> put back in front of it, when the existing
    /// doc comment has one and the replacement's has none. Null when there is nothing to keep.
    /// </summary>
    private static string? SummaryKept(string src, DeclarationAnchor a, string text, string newline)
    {
        var existing = SourceText.Of(src[LineStart(src, a.TriviaStart)..a.Start]).Lines.Select(l => l.TrimStart()).ToList();
        var incoming = SourceText.BlockOf(text);
        var leading  = incoming.TakeWhile(l => l.TrimStart().StartsWith("///", StringComparison.Ordinal)).ToList();

        if (leading.Count == 0 || leading.Any(l => l.Contains("<summary>", StringComparison.Ordinal))) return null;

        var open  = existing.FindIndex(l => l.StartsWith("///", StringComparison.Ordinal) && l.Contains("<summary>", StringComparison.Ordinal));
        var close = open < 0 ? -1 : existing.FindIndex(open, l => l.Contains("</summary>", StringComparison.Ordinal));
        if (open < 0 || close < 0) return null;

        return string.Join(newline, [.. existing.Skip(open).Take(close - open + 1), .. incoming.Select(l => l.TrimStart()
            is var trimmed && trimmed.StartsWith("///", StringComparison.Ordinal) ? trimmed : l)]);
    }

    /// <summary>Whether a block of replacement text begins with a comment in this language.</summary>
    private static bool OpensWithComment(string grammarId, string text)
    {
        var first = SourceText.BlockOf(text).FirstOrDefault(l => l.Trim().Length > 0)?.Trim();
        if (first is not { Length: > 0 }) return false;

        // `#` is a comment in Python and Ruby and a preprocessor directive in C#, so the marker set has to
        // follow the language rather than be a union of all of them.
        return grammarId switch
        {
            "python" or "ruby"                   => first.StartsWith('#'),
            "xml" or "xaml" or "html" or "razor" => first.StartsWith("<!--", StringComparison.Ordinal),
            _ => first.StartsWith("//", StringComparison.Ordinal)
              || first.StartsWith("/*", StringComparison.Ordinal),
        };
    }

    /// <summary>Whether a replacement signature opens with an attribute of its own, and so means to replace the
    /// ones already on the declaration rather than to be written underneath them.</summary>
    private static bool OpensWithAttribute(string grammarId, string text)
    {
        var first = SourceText.BlockOf(text).FirstOrDefault(l => l.Trim().Length > 0)?.Trim();
        if (first is not { Length: > 0 }) return false;

        return grammarId switch
        {
            "rust" => first.StartsWith("#[", StringComparison.Ordinal),
            "python" or "ruby" or "java" or "kotlin" or "scala"
                or "typescript" or "tsx" or "javascript" => first.StartsWith('@'),
            _ => first.StartsWith('['),
        };
    }

    private static (string? Text, string? Error) Delete(string src, DeclarationAnchor a)
    {
        // Whole lines, so no indentation is left stranded, and one adjacent blank line goes with it —
        // otherwise every deletion leaves a widening gap behind.
        //
        // The blank ABOVE is preferred, because that is the separator this declaration owns. Falling back to
        // the one below matters for the first member of a body, where there is nothing above but the opening
        // brace: taking neither left a blank line stranded at the top of the block.
        var from = LineStart(src, a.TriviaStart);
        var to   = LineEndInclusive(src, a.End);

        if (PrecedingBlankLine(src, from) is { } above) from = above;
        else if (BlankLine(src, to + 1, out var below)) to = below;

        return (src[..from] + src[Math.Min(to + 1, src.Length)..], null);
    }

    private static (string? Text, string? Error) Signature(string src, DeclarationAnchor a, string? text,
                                                           string indent, string newline, string grammarId,
                                                           List<string> notes)
    {
        if (text is null) return (null, "Replacement signature is required.");
        if (a.BodyStart is not { } bodyStart)
            return (null, $"The parser gives this {a.NodeType} no body, so its signature cannot be replaced "
                        + "on its own — replace the whole declaration instead.");

        // Stop at the last real character before the body so the whitespace between the two is kept: it is
        // the file's own formatting, and a caller supplying a signature should not have to reproduce it.
        var end = bodyStart;
        while (end > a.Start && char.IsWhiteSpace(src[end - 1])) end--;

        // The grammar nests attributes inside the declaration, so starting at its first character wrote over
        // them: a [TestMethod] disappeared every time its method was re-signed. Begin after them instead,
        // keeping the whitespace that follows for the same reason as above — unless the replacement brings
        // attributes of its own, where keeping the old ones too declares them twice, which compiles and so is
        // only ever caught by reading the file.
        var start = a.Start;
        if (a.AttributesEnd is { } attributes)
        {
            if (OpensWithAttribute(grammarId, text))
                notes.Add("the replacement opens with an attribute, so it replaced the existing ones rather than "
                        + "being added below them.");
            else
            {
                start = attributes;
                while (start < end && char.IsWhiteSpace(src[start])) start++;
            }
        }

        return (Splice(src, start, end, Block(text, indent, newline, indentFirst: false)), null);
    }

    private static (string? Text, string? Error) Body(string src, DeclarationAnchor a, string? text,
                                                      string indent, string newline)
    {
        if (text is null) return (null, "Replacement body is required.");
        if (a.BodyStart is not { } start || a.BodyEnd is not { } end)
            return (null, $"The parser gives this {a.NodeType} no body to replace.");
        // The splice starts at the brace, so the indentation in front of it is never consumed and must not be
        // written again — indenting the first line here put the opening brace one level in from its own member.
        return (Splice(src, start, end, Block(text, indent, newline, indentFirst: false)), null);
    }

    private static (string? Text, string? Error) Rename(string src, DeclarationAnchor a, string? renameTo)
    {
        if (renameTo is not { Length: > 0 } name) return (null, "A new name is required.");
        if (a.NameStart is not { } start || a.NameEnd is not { } end)
            return (null, $"The parser gives this {a.NodeType} no name field, so it cannot be renamed.");
        return (src[..start] + name + src[end..], null);
    }

    private static (string? Text, string? Error) InsertBefore(string src, DeclarationAnchor a, string? text,
                                                              string indent, string newline)
    {
        if (text is null) return (null, "Text to insert is required.");
        text = WithoutBlankEnds(text);
        var at = LineStart(src, a.TriviaStart);   // above the doc comment, not between it and its declaration
        return (src[..at] + Block(text, indent, newline) + newline + newline + src[at..], null);
    }

    private static (string? Text, string? Error) InsertAfter(string src, DeclarationAnchor a, string? text,
                                                             string indent, string newline)
    {
        if (text is null) return (null, "Text to insert is required.");
        text = WithoutBlankEnds(text);
        var at = Math.Min(LineEndInclusive(src, a.End) + 1, src.Length);
        return (src[..at] + newline + Block(text, indent, newline) + newline + src[at..], null);
    }

    /// <summary>
    /// The text without blank lines at either end. How far an inserted declaration sits from its neighbours is the edit's to
    /// decide, and it already separates one with a blank line — so a payload that brought its own, as one copied with the
    /// line above it does, came out with two.
    /// </summary>
    private static string WithoutBlankEnds(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var first = Array.FindIndex(lines, l => l.Trim().Length > 0);
        if (first < 0) return "";
        var last = Array.FindLastIndex(lines, l => l.Trim().Length > 0);
        return string.Join('\n', lines[first..(last + 1)]);
    }

    private static (string? Text, string? Error) Append(string src, DeclarationAnchor a, string? text,
                                                        string indent, string newline, SourceText shape)
    {
        if (text is null) return (null, "Text to append is required.");
        text = WithoutBlankEnds(text);
        if (a.BodyStart is not { } bodyStart)
            return (null, $"The parser gives this {a.NodeType} no body, so there is nothing to append into. "
                        + "Append targets a type; use insert-after for a free-standing declaration.");

        var inner = MemberIndent(src, a) ?? indent + shape.IndentUnit();

        // After the last thing actually in the body. Saying it that way rather than "before the closing
        // brace" is what makes this work for Python, whose body ends with its last statement and has no
        // brace to sit before — phrased the other way it inserted INTO the last method.
        if (a.BodyContentEnd is { } contentEnd)
        {
            var at     = Math.Min(LineEndInclusive(src, contentEnd) + 1, src.Length);
            var spacer = newline;
            return (src[..at] + spacer + Block(text, inner, newline) + newline + src[at..], null);
        }

        // An empty body: nothing to sit after, so sit just inside it — and with no blank line, because a
        // gap above the only member of an otherwise empty type reads as an accident.
        var opening = Math.Min(LineEndInclusive(src, bodyStart) + 1, src.Length);
        return (src[..opening] + Block(text, inner, newline) + newline + src[opening..], null);
    }

    private static (string? Text, string? Error) Doc(string src, DeclarationAnchor a, string? text,
                                                     string indent, string newline)
    {
        if (text is null) return (null, "Doc comment text is required.");
        var from = LineStart(src, a.TriviaStart);
        var to   = LineStart(src, a.Start);       // an empty range when there is no doc yet, so this inserts
        return (src[..from] + Block(text, indent, newline) + newline + src[to..], null);
    }

    /// <summary>
    /// Find-and-replace, bounded to the declaration. This is the safe form of the stream edit people reach
    /// for otherwise: the search is literal unless asked otherwise, so a <c>(</c> or a <c>.</c> in the
    /// fragment cannot quietly match something else; the range cannot run past the declaration, so a common
    /// identifier cannot be rewritten across the file; an unexpected number of matches is refused rather
    /// than applied; and the result still has to parse.
    /// </summary>
    /// <param name="astPath">The declaration being edited, so a "not found" message can rule it out when
    /// suggesting where the text does live. Empty for a whole-file substitution.</param>
    private static (string? Text, string? Error) Substitute(string grammarId, string src, DeclarationAnchor a,
                                                             string? replacement, Options o, string newline,
                                                             string astPath, List<string> notes)
    {
    if (o.Find is not { Length: > 0 } rawFind) return (null, "Text to find is required for a substitution.");
    if (replacement is null) return (null, "Replacement text is required (use an empty string to delete).");

    var attempt = SubstituteFrom(grammarId, src, a, a.Start, rawFind, replacement, o, newline, notes);

    // The doc comment and attributes above a declaration are part of it — a parameter renamed in the signature is
    // renamed in its <param> as well — and they were out of reach. Searched only when the declaration itself does not
    // have the text, so nothing that matched exactly once before can now match twice.
    if (attempt.Missing && a.TriviaStart < a.Start
        && SubstituteFrom(grammarId, src, a, a.TriviaStart, rawFind, replacement, o, newline, notes) is { Missing: false } wider)
    {
        notes.Add("found in the doc comment or attributes above the declaration");
        attempt = wider;
    }

    if (attempt.Missing)
        return (null, o.FindIsRegex
            ? RegexMatchesNothing(rawFind, astPath)
            : NotFound(grammarId, src, a, rawFind.Replace("\r\n", "\n"), astPath));
    if (attempt.Error is { } error) return (null, error);

    notes.AddRange(Reindented(src, attempt.Text!));
    return (attempt.Text, null);
    }

    /// <summary>The substitution over the declaration from <paramref name="from"/> to its end — its start, or the start of
    /// the doc comment above it. <c>Missing</c> when the text is not there, which the caller may try wider.</summary>
    private static (string? Text, string? Error, bool Missing) SubstituteFrom(string grammarId, string src, DeclarationAnchor a,
                                                                              int from, string rawFind, string replacement,
                                                                              Options o, string newline, List<string> notes)
    {
        // Matched with every line break read as LF, whatever the file keeps, and spliced back into the text as
        // it is. A search typed on a command line arrives LF, and this checkout keeps CRLF: matched raw, no
        // fragment spanning two lines could ever be found, and the refusal blamed the fragment. Everything
        // below works in LF and the splice gives the replacement the file's own endings.
        // From the start of its line when only indentation comes before it. Sliced at the declaration - or at the comment above
        // it - the first line had no indentation to take, so a replacement matched there lost every level of it on every line.
        var lineStart = LineStart(src, from);
        if (string.IsNullOrWhiteSpace(src[lineStart..from])) from = lineStart;

        var view  = LineBreakView.Of(src[from..a.End]);
        var body  = view.Text;
        var edits = new List<(int Start, int End, string Text)>();

        // Where a match touches a string literal spanning lines, it is written character for character: whitespace there is
        // the string's value, so placing lines would be a guess (see LiteralsSpanningLines). Parsed for only when something matched.
        List<(int Start, int End)>? literals = null;
        bool AsItStands(int start, int end) =>
            (literals ??= LiteralsSpanningLines(grammarId, src)).Exists(l => from + view.ToOriginal(start) < l.End && from + view.ToOriginal(end) > l.Start);
        var verbatim = replacement.Replace("\r\n", "\n");

        if (o.FindIsRegex)
        {
            Regex regex;
            try { regex = new Regex(rawFind, RegexOptions.None, TimeSpan.FromSeconds(2)); }
            catch (ArgumentException ex) { return (null, $"'{rawFind}' is not a valid regular expression: {ex.Message}", false); }

            var matches = regex.Matches(body);
            if (matches.Count == 0) return (null, null, true);
            if (matches.Count > 1 && !o.AllOccurrences) return (null, Ambiguous(rawFind, matches.Count), false);
            if (matches.Count > 1) notes.Add($"replaced {matches.Count} occurrences");

            foreach (Match m in matches)
                edits.Add(AsItStands(m.Index, m.Index + m.Length)
                    ? (m.Index, m.Index + m.Length, m.Result(verbatim))
                    : WholeLineWhenEmptied(body, m.Index, m.Index + m.Length, Expanded(body, m, replacement), Floor(edits)));
            if (matches.Any(m => AsItStands(m.Index, m.Index + m.Length))) notes.Add(WrittenAsItStands);
            return (src[..from] + view.Splice(edits, newline) + src[a.End..], null, false);
        }

        var find = rawFind.Replace("\r\n", "\n");

        // Exact first, so a caller who reproduced the text byte-for-byte gets the match it asked for, at
        // character granularity.
        var exact = Positions(body, find);
        if (exact.Count > 1 && !o.AllOccurrences) return (null, Ambiguous(find, exact.Count), false);
        if (exact.Count > 0)
        {
            if (exact.Count > 1) notes.Add($"replaced {exact.Count} occurrences");
            foreach (var at in exact)
                edits.Add(AsItStands(at, at + find.Length)
                    ? (at, at + find.Length, verbatim)
                    : WholeLineWhenEmptied(body, at, at + find.Length, Placed(body, at, at + find.Length, find, replacement), Floor(edits)));
            if (exact.Any(at => AsItStands(at, at + find.Length))) notes.Add(WrittenAsItStands);
            return (src[..from] + view.Splice(edits, newline) + src[a.End..], null, false);
        }

        // Then ignoring indentation. Everywhere else this tool promises the caller does not handle
        // whitespace — text written flush-left lands indented — and then `find` demanded it byte-for-byte.
        // A fragment copied out of a listing has whatever indentation it had there, or none, and failing on
        // that is a papercut with no upside. Exact still wins, so nothing that used to work changes.
        var loose = LooseMatches(body, find);
        if (loose.Count > 1 && !o.AllOccurrences) return (null, Ambiguous(find, loose.Count), false);
        if (loose.Count == 0) return (null, null, true);

        // Ignoring indentation is exactly the guess a literal spanning lines refuses: say where the text is, with its whitespace.
        var inLiteral = loose.FindIndex(m => AsItStands(m.Start, m.End));
        if (inLiteral >= 0)
            return (null, NotAsItStands(src, from + view.ToOriginal(loose[inLiteral].Start), from + view.ToOriginal(loose[inLiteral].End)), false);

        notes.Add(loose.Count == 1
            ? "matched ignoring indentation"
            : $"replaced {loose.Count} occurrences, matched ignoring indentation");

        foreach (var (start, end) in loose)
            edits.Add(WholeLineWhenEmptied(body, start, end, Placed(body, start, end, find, replacement), Floor(edits)));
        return (src[..from] + view.Splice(edits, newline) + src[a.End..], null, false);
    }

    /// <summary>
    /// An edit that empties the line it begins on, taken from the start of that line, so the line goes whole.
    /// <para>
    /// A find begins where its text does, after the line's indentation. When it runs to the end of the line and what replaces
    /// it puts nothing there, that indentation was left behind with nothing to indent: in front of the next line when the find
    /// took the line break, which then sat a level deeper for each line removed above it (an attribute deleted from over a
    /// method left the method at 8 spaces, two stacked at 12), or as trailing whitespace when it did not. Only whitespace
    /// stands before the find, so taking it too removes nothing the caller can see.
    /// </para>
    /// </summary>
    /// <param name="floor">Where the edit before this one ended: two edits on one line never overlap.</param>
    private static (int Start, int End, string Text) WholeLineWhenEmptied(string body, int start, int end, string text, int floor)
    {
        var lineStart = Math.Max(LineStart(body, start), floor);
        if (end <= start || lineStart >= start || !body.AsSpan(lineStart, start - lineStart).IsWhiteSpace()) return (start, end, text);

        var runsToLineEnd = end >= body.Length || body[end] == '\n' || body[end - 1] == '\n';
        var leavesNothing = text.Length == 0 || text[0] == '\n';
        return runsToLineEnd && leavesNothing ? (lineStart, end, text) : (start, end, text);
    }

    /// <summary>Where the last edit planned so far ends, or the start of the text when there is none.</summary>
    private static int Floor(List<(int Start, int End, string Text)> edits) => edits.Count > 0 ? edits[^1].End : 0;

    /// <summary>
    /// A note for every line an edit left with its text as it was and its indentation changed — what a placement gone wrong
    /// leaves, and what nothing else catches, because it compiles. A re-indent can be meant, as when lines are wrapped in a
    /// new block, so this says what moved rather than refusing it.
    /// </summary>
    private static IEnumerable<string> Reindented(string before, string after)
    {
        var hunk     = HunkOf(before, after);
        var unmoved  = hunk.Removed.Where(l => l.Trim().Length > 0).GroupBy(l => l, StringComparer.Ordinal)
                           .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var indentOf = hunk.Removed.Where(l => l.Trim().Length > 0).GroupBy(l => l.Trim(), StringComparer.Ordinal)
                           .ToDictionary(g => g.Key, g => SourceText.IndentOf(g.First()).Length, StringComparer.Ordinal);

        var moved = new List<string>();
        for (var i = 0; i < hunk.Added.Count; i++)
        {
            var line = hunk.Added[i];
            if (line.Trim().Length == 0) continue;
            if (unmoved.TryGetValue(line, out var left) && left > 0) { unmoved[line] = left - 1; continue; }
            if (indentOf.TryGetValue(line.Trim(), out var was))
                moved.Add($"line {hunk.Line + i} {Quote(line.Trim())} from {was} to {SourceText.IndentOf(line).Length}");
        }

        if (moved.Count > 0)
            yield return $"{moved.Count} line(s) kept their text and changed their indentation - check it is meant: "
                       + string.Join("; ", moved.Take(3)) + (moved.Count > 3 ? "; ..." : "");
    }

    /// <summary>Why a regular expression found nothing. Not the literal find's message: a regular expression is matched as
    /// written, so the indentation that message says is set aside is not.</summary>
    private static string RegexMatchesNothing(string pattern, string astPath) =>
        $"the regular expression {Quote(pattern)} matches nothing in {(astPath.Length == 0 ? "this file" : "this declaration")}, "
      + "so nothing was changed. It is matched as written - indentation is not set aside as it is for a literal find - against "
      + "the text with every line break read as \\n.";

    /// <summary>
    /// A literal replacement for the text between <paramref name="start"/> and <paramref name="end"/>, indented
    /// to line up with the lines it replaces.
    /// <para>
    /// The indentation a replacement gets is the file's for the search's own margin, read off the first line of the search
    /// that can say: its first line with content, unless that line begins part-way along its line in the file, where its own
    /// indentation is hidden. A git conflict marker sits at column 0 whatever the code around it, so it says nothing and is
    /// passed over: a find over a whole conflict hunk takes its margin from the code inside it.
    /// </para>
    /// <para>
    /// A line of the replacement at the replacement's own margin that is a line of the search, apart from whitespace, is that
    /// line kept, and keeps the indentation the file gives it — so the lines kept out of a conflict hunk, or a closing brace
    /// carried over from the search, land where they were whichever depth the rest of the search sat at. The lines after a kept
    /// one are placed from its depth until the next, so a new line written beside a kept one lands beside it. The two are
    /// matched in order, the way a diff matches lines.
    /// </para>
    /// <para>
    /// Part-way along a line, the first line's own indentation is hidden, so it takes no part in deciding the
    /// margin. The same goes for the replacement when the search was written with its continuation lines
    /// indented, as copied: the replacement is then read the same way. Written flush-left, both keep the rule
    /// they always had, where every line is relative to the first.
    /// </para>
    /// </summary>
    private static string Placed(string body, int start, int end, string find, string replacement)
    {
        var lineStart   = LineStart(body, start);
        var indentFirst = start == lineStart;
        var searched    = SourceText.BlockOf(find);

        // The file's lines under the match, each beside the search line that matched it.
        var fileLines = new List<string>();
        for (var at = lineStart; at <= end && at <= body.Length;)
        {
            var next = body.IndexOf('\n', at);
            fileLines.Add(next < 0 ? body[at..] : body[at..next]);
            if (next < 0 || next >= end) break;
            at = next + 1;
        }

        // The lines the file shows whole, with content in both: every one but a first that begins part-way along its line.
        var shown = Enumerable.Range(0, Math.Min(fileLines.Count, searched.Count))
            .Where(k => (indentFirst || k > 0) && fileLines[k].Trim().Length > 0 && searched[k].Trim().Length > 0)
            .ToList();
        var considered = shown.Where(k => !IsConflictMarker(fileLines[k])).ToList();
        if (considered.Count == 0) return Indented(body, start, replacement, "\n");

        var searchMargin = SourceText.CommonIndent([.. considered.Select(k => searched[k])]).Length;

        // The file's indentation at the search's margin, read off the first line that has it.
        string? margin = null;
        foreach (var k in considered)
        {
            var fileIndent = SourceText.IndentOf(fileLines[k]);
            var deeper     = SourceText.IndentOf(searched[k]).Length - searchMargin;
            if (deeper > fileIndent.Length) continue;
            margin = fileIndent[..(fileIndent.Length - deeper)];
            break;
        }
        if (margin is null) return Indented(body, start, replacement, "\n");

        var copied = !indentFirst && searchMargin > 0;
        var block  = SourceText.BlockOf(replacement);

        // A single line written with its indentation is placed as written (see Block).
        if (block is [var only] && only.Length > 0 && only[0] is ' ' or '\t')
            return Block(replacement, margin, "\n", indentFirst, commonFromSecond: copied);

        var common = SourceText.CommonIndent(copied ? [.. block.Skip(1)] : block);
        string Own(string line) =>
            line.StartsWith(common, StringComparison.Ordinal) ? line[common.Length..] : line.TrimStart();

        var kept = KeptLines(block, Own, indentFirst ? 0 : 1, shown, searched, fileLines);

        var lines  = new List<string>(block.Count);
        var anchor = margin;
        for (var i = 0; i < block.Count; i++)
        {
            var line = block[i];
            if (line.Trim().Length == 0) { lines.Add(""); continue; }

            // The first line lands after the indentation already in front of the match.
            if (i == 0 && !indentFirst) { lines.Add(copied ? line : Own(line)); continue; }

            var own = Own(line);
            if (kept.TryGetValue(i, out var keptIndent)) anchor = keptIndent;
            lines.Add(anchor + own);
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The replacement's lines that are lines of the search kept, each with the file's indentation for the line it keeps.
    /// <para>
    /// Only a line at the replacement's own margin is a candidate: one the caller indented within the replacement says where it
    /// goes relative to the lines around it, and that is kept. Matched as a diff matches lines — the longest run the two have
    /// in common, in order, ties going to the earlier line, since a replacement most often keeps the lines it found and adds
    /// after them — so a line written twice is kept once, where it sits in the search.
    /// </para>
    /// </summary>
    /// <param name="first">The first replacement line that can be placed: 1 when the replacement begins part-way along a line.</param>
    /// <param name="shown">The search lines whose file line is shown whole.</param>
    private static Dictionary<int, string> KeptLines(IReadOnlyList<string> block, Func<string, string> own, int first,
                                                     List<int> shown, IReadOnlyList<string> searched, List<string> fileLines)
    {
        var candidates = Enumerable.Range(first, Math.Max(0, block.Count - first))
            .Where(i => own(block[i]) is { Length: > 0 } o && o[0] is not (' ' or '\t'))
            .ToList();

        var kept = new Dictionary<int, string>();
        if (candidates.Count == 0 || shown.Count == 0) return kept;

        var texts = candidates.Select(i => block[i].Trim()).ToArray();
        var finds = shown.Select(k => searched[k].Trim()).ToArray();

        // The longest common run of what follows each pair, so the walk forward can take the first match that keeps it longest.
        var common = new int[texts.Length + 1, finds.Length + 1];
        for (var i = texts.Length - 1; i >= 0; i--)
            for (var j = finds.Length - 1; j >= 0; j--)
                common[i, j] = texts[i] == finds[j]
                    ? common[i + 1, j + 1] + 1
                    : Math.Max(common[i + 1, j], common[i, j + 1]);

        for (int i = 0, j = 0; i < texts.Length && j < finds.Length;)
        {
            if (texts[i] == finds[j] && common[i, j] == common[i + 1, j + 1] + 1)
            {
                kept[candidates[i]] = SourceText.IndentOf(fileLines[shown[j]]);
                i++; j++;
            }
            else if (common[i + 1, j] >= common[i, j + 1]) i++;
            else j++;
        }
        return kept;
    }

    /// <summary>
    /// A regular-expression replacement for one match, indented for where it lands — with what the groups
    /// captured left exactly as the file had it.
    /// <para>
    /// Expanding <c>$1</c> first and indenting the result treated text lifted out of the file as though the
    /// caller had typed it flush-left: a capture spanning lines had the destination's indentation added on top
    /// of its own (24 spaces became 56), and one that was the indentation got it twice. The template is what
    /// the caller wrote, so the template is what gets indented. A line that begins inside a capture begins with
    /// the file's own text and is kept as it came; a line that begins with the caller's text is indented like
    /// any other payload.
    /// </para>
    /// </summary>
    private static string Expanded(string body, Match m, string template)
    {
        template = template.Replace("\r\n", "\n");

        var text     = new StringBuilder();
        var captured = new List<(int Start, int End)>();
        var from     = 0;
        foreach (Match token in Substitution.Matches(template))
        {
            text.Append(template, from, token.Index - from);
            from = token.Index + token.Length;

            if (token.Value == "$$") { text.Append('$'); continue; }

            var value = m.Result(token.Value);
            if (value == token.Value) { text.Append(value); continue; }   // not a group this pattern has

            captured.Add((text.Length, text.Length + value.Length));
            text.Append(value);
        }
        text.Append(template, from, template.Length - from);

        var expanded = text.ToString();

        // No capture, or a single line the caller began with whitespace: exactly what a literal replacement
        // does, including its one rule for a line whose indentation can only mean "put it here".
        if (captured.Count == 0 || (!expanded.Contains('\n') && captured[0].Start > 0 && expanded[0] is ' ' or '\t'))
            return Indented(body, m.Index, expanded, "\n");

        var lineStart   = LineStart(body, m.Index);
        var indent      = SourceText.IndentOf(body[lineStart..]);
        var indentFirst = m.Index == lineStart;

        // Each line, and whether its first character is the file's (inside a capture) or the caller's.
        var lines = new List<(string Text, bool FromFile)>();
        for (var start = 0; ;)
        {
            var end  = expanded.IndexOf('\n', start);
            var line = end < 0 ? expanded[start..] : expanded[start..end];
            lines.Add((line, line.Length > 0 && captured.Exists(c => start >= c.Start && start < c.End)));
            if (end < 0) break;
            start = end + 1;
        }

        var common = SourceText.CommonIndent([.. lines.Where(l => !l.FromFile).Select(l => l.Text)]);
        var result = new List<string>(lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            var (line, fromFile) = lines[i];
            if (fromFile)                { result.Add(line); continue; }
            if (line.Trim().Length == 0) { result.Add(i == 0 ? line : ""); continue; }

            var own = line.StartsWith(common, StringComparison.Ordinal) ? line[common.Length..] : line.TrimStart();
            // The first line starts wherever the match did. Part-way along a line, the indentation in front of
            // it is already in the file.
            result.Add(i == 0 && !indentFirst ? own : indent + own);
        }
        return string.Join("\n", result);
    }

    /// <summary>A substitution in a .NET replacement pattern: <c>$1</c>, <c>${name}</c>, <c>$$</c>,
    /// <c>$&amp;</c>, <c>$`</c>, <c>$'</c>, <c>$+</c>, <c>$_</c>.</summary>
    private static readonly Regex Substitution = new(@"\$(?:\d+|\{[^{}]+\}|[$&`'+_])", RegexOptions.CultureInvariant);

    /// <summary>
    /// Where the file's string literals span lines, as offsets into it: the places a substitution is matched and written
    /// character for character (see <see cref="SubstituteFrom"/>).
    /// <para>
    /// Whitespace inside such a literal is the string's value. Placing a replacement - working out from the lines it replaces
    /// where its own lines should start - is a guess there, and every rule for guessing has been wrong for some literal: the
    /// rule was rewritten more than once, and a payload copied out of the file still came back with the literal's baseline
    /// applied twice, or what stood before a find part-way along a line kept and the text's own indentation added on top.
    /// So nothing is guessed: a find must match the literal's whitespace exactly, and its text lands exactly as written. The
    /// cases that settle this are EditIndentationRuleTests, which are the rule's specification.
    /// </para>
    /// <para>
    /// A literal on one line is left to the code rule: no line can start inside it, so placing lines never touches its value,
    /// and an ordinary statement holding a <c>"..."</c> keeps the flush-left convenience everything else has.
    /// </para>
    /// <para>
    /// Asked of the parser rather than worked out here. tree-sitter already knows what a string is - knowing is what lets it
    /// colour them - and its answer covers plain, verbatim, raw and interpolated forms in every grammar. XML colours every
    /// attribute value as a string, and an attribute value's indentation is the file's, so in XML there are none.
    /// </para>
    /// </summary>
    private static List<(int Start, int End)> LiteralsSpanningLines(string grammarId, string source)
    {
        if (grammarId.Length == 0 || TreeSitterLanguages.IsXml(grammarId)) return [];

        using var highlighter = CodeHighlighter.TryCreate(grammarId);
        if (highlighter is null) return [];

        // A literal can come back in pieces - an interpolation splits one - so touching pieces are joined first.
        var spans = new List<(int Start, int End)>();
        foreach (var span in highlighter.Highlight(source).Where(s => s.Capture == "string").OrderBy(s => s.Start))
        {
            var end = span.Start + span.Length;
            if (spans.Count > 0 && span.Start <= spans[^1].End) spans[^1] = (spans[^1].Start, Math.Max(spans[^1].End, end));
            else spans.Add((span.Start, end));
        }
        return [.. spans.Where(s => source.AsSpan(s.Start, s.End - s.Start).Contains('\n'))];
    }

    /// <summary>Said when a substitution was written character for character, inside a literal spanning lines.</summary>
    private const string WrittenAsItStands =
        "this is inside a string literal that spans lines, so it was matched and written character for character - nothing was re-indented";

    /// <summary>
    /// The refusal for a find that is inside a literal spanning lines only when indentation is ignored: the lines as they are,
    /// numbered, with every space and tab shown, so the next find can be written exactly.
    /// </summary>
    private static string NotAsItStands(string src, int start, int end)
    {
        var first  = LineStart(src, start);
        var number = src.AsSpan(0, first).Count('\n') + 1;
        var last   = src.IndexOf('\n', Math.Max(start, end - 1));
        var lines  = src[first..(last < 0 ? src.Length : last)].Replace("\r", "").Split('\n');

        return "the text is here only when indentation is ignored, and it is inside a string literal that spans lines, where a "
             + "find is matched and its text written character for character - the whitespace is the string's value, so none is "
             + "guessed. The lines as they are (· a space, → a tab):\n"
             + string.Join("\n", lines.Select((line, i) => $"  {number + i,5}  {line.Replace(' ', '·').Replace('\t', '→')}"));
    }

    /// <summary>
    /// Refuses a whole source file handed to an edit that expects one declaration.
    /// <para>
    /// This is the mistake of reaching for <c>replace</c> with the contents of a file: the imports and the
    /// namespace go inside the declaration being replaced, which produces a second file-scoped namespace nested
    /// in the first. Nothing downstream catches it — tree-sitter's parse is error-tolerant, so "does it still
    /// parse" says yes, and the first sign of trouble is the compiler, one round trip later.
    /// </para>
    /// <para>
    /// The payload is asked rather than pattern-matched: parsed on its own, a file declares imports and a
    /// fragment does not. That distinction is the parser's to make, and it is free here because the same
    /// extractor is already loaded to resolve the target.
    /// </para>
    /// </summary>
    private static string? WholeFileGivenToDeclarationEdit(string grammarId, Op op, string? text)
    {
        if (text is not { Length: > 0 }) return null;
        if (op is not (Op.Replace or Op.InsertBefore or Op.InsertAfter or Op.Append or Op.Doc)) return null;

        IReadOnlyList<ImportRef> imports;
        try { imports = new CodeStructureExtractor().Extract(grammarId, text).Imports; }
        catch { return null; }   // unparseable payloads are somebody else's error to report

        if (imports.Count == 0) return null;

        return $"this replacement declares {imports.Count} import(s), so it looks like a whole file rather than "
             + "one declaration — putting it here would nest its imports and namespace inside the declaration "
             + "being edited, which compiles as a second file-scoped namespace and fails the build. Use "
             + "`graph edit create <path>` for a new file, `graph edit import` for a using directive, or drop "
             + "the header and pass just the declaration. Nothing written.";
    }

    /// <summary>
    /// Replacement text indented for where it is going.
    /// <para>
    /// The tool's one promise about whitespace is that the caller does not handle it — text written
    /// flush-left lands correctly indented. A literal substitution used to be the exception, inserting the
    /// replacement byte-for-byte, so a multi-line fragment written flush-left produced flush-left
    /// continuation lines inside an indented body. That compiles, so nothing catches it except reading the
    /// file afterwards; an undocumented carve-out in the one guarantee everything else keeps is worse than
    /// no guarantee.
    /// </para>
    /// <para>
    /// The first line is indented only when the match began at column 0 — i.e. the search text swallowed the
    /// line's indentation, so the replacement has to supply it again. When the match starts after the
    /// indentation (or mid-line), the file already provides it and adding it would double it.
    /// </para>
    /// </summary>
    private static string Indented(string body, int at, string replacement, string newline)
    {
        var lineStart = LineStart(body, at);
        return Block(replacement, SourceText.IndentOf(body[lineStart..]), newline, indentFirst: at == lineStart);
    }

    /// <summary>Where each non-overlapping occurrence of <paramref name="needle"/> starts.</summary>
    private static List<int> Positions(string haystack, string needle)
    {
        var at = new List<int>();
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            at.Add(i);
        return at;
    }

    /// <summary>
    /// Ranges within <paramref name="body"/> whose content matches <paramref name="find"/> once each line's own
    /// indentation is set aside.
    /// <para>
    /// A one-line search matches whole lines. A longer one may also begin part-way along its first line and
    /// end part-way along its last — a fragment is copied from wherever the interesting part starts, which is
    /// seldom a line start, and the lines in between are what indentation could have made different. The ends
    /// stay character-exact, so what was after the fragment on its last line is left where it was.
    /// </para>
    /// </summary>
    private static List<(int Start, int End)> LooseMatches(string body, string find)
    {
        var pattern = SourceText.BlockOf(find).Select(l => l.Trim()).ToList();
        var found   = new List<(int, int)>();
        if (pattern.Count == 0) return found;

        var lines = LineSpans(body);
        var last  = pattern.Count - 1;
        for (var i = 0; i + pattern.Count <= lines.Count; i++)
        {
            int? start = null, end = null;
            var matched = true;
            for (var k = 0; k < pattern.Count && matched; k++)
            {
                var (lineStart, lineEnd) = lines[i + k];
                var line    = body[lineStart..lineEnd];
                var trimmed = line.Trim();

                if (trimmed == pattern[k])
                {
                    if (k == 0) start = lineStart;
                    if (k == last) end = lineEnd;
                    continue;
                }

                // Only the ends of a multi-line fragment may be partial, and only by what a copy leaves off:
                // the start of its first line, the end of its last. A blank search line is never partial.
                if (pattern.Count > 1 && pattern[k].Length > 0 && k == 0
                    && line.TrimEnd().EndsWith(pattern[k], StringComparison.Ordinal))
                {
                    start = lineStart + line.TrimEnd().Length - pattern[k].Length;
                    continue;
                }
                if (pattern.Count > 1 && pattern[k].Length > 0 && k == last
                    && line.TrimStart().StartsWith(pattern[k], StringComparison.Ordinal))
                {
                    end = lineStart + (line.Length - line.TrimStart().Length) + pattern[k].Length;
                    continue;
                }
                matched = false;
            }

            if (!matched) continue;
            found.Add((start!.Value, end!.Value));
            i += last;                                     // matches never overlap
        }
        return found;
    }

    /// <summary>Each line's [start, end) offsets, the end stopping before the newline.</summary>
    private static List<(int Start, int End)> LineSpans(string text)
    {
        var spans = new List<(int, int)>();
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i != text.Length && text[i] != '\n') continue;
            var end = i > start && text[i - 1] == '\r' ? i - 1 : i;
            spans.Add((start, end));
            start = i + 1;
        }
        return spans;
    }

    private static string Ambiguous(string find, int count) =>
        $"{Quote(find)} occurs {count} times in this declaration. Make the search text unique — extending it "
      + "with the line above or below is usually enough — or ask for all occurrences explicitly.";

    /// <summary>
    /// Why the search found nothing, and where to look instead. Naming the declaration that <i>does</i>
    /// contain the text turns "not found" from a dead end into the next call: the usual cause is having the
    /// right fragment and the wrong declaration.
    /// </summary>
    private static string NotFound(string grammarId, string src, DeclarationAnchor a, string find, string astPath)
    {
        // A whole-file substitution has no declaration to talk about, and saying "this declaration" to someone
        // who addressed a file sent them looking for one.
        if (astPath.Length == 0) return NotFoundInFile(src, find);

        // Only when more than its first line agrees: a first line alone ("{", a common call) says little about
        // whether this is the declaration meant, and the check below may know one that holds all of it.
        if (NearestMiss(src, a.Start, a.End, find, minimum: 2) is { } nearest)
            return $"{Quote(find)} does not occur in this declaration, so nothing was changed. {nearest}";

        var probe = SourceText.BlockOf(find).FirstOrDefault()?.Trim();
        if (probe is { Length: > 0 })
        {
            // The tightest declaration containing it, not the first: every member is also inside its type,
            // and being told the text is "in Widget" when it is in Widget.Reset is not an answer.
            //
            // Excluded by PATH, not by range. Range containment looked right and was not: a declaration's
            // line span starts at the beginning of its first line, while its anchor starts after that line's
            // indentation, so the declaration failed to contain itself and the message named the very node
            // the caller had just passed — telling them to do what they had just done.
            var elsewhere = Declarations(grammarId, src)
                .Where(d => d.Line > 0 && d.EndLine >= d.Line
                         && !string.Equals(d.AstPath, astPath, StringComparison.Ordinal))
                .Select(d => (Decl: d, From: OffsetOfLine(src, d.Line), To: OffsetOfLine(src, d.EndLine + 1)))
                .Where(x => x.To <= a.Start || x.From >= a.End)             // and nothing overlapping it
                .Where(x => src[x.From..x.To].Contains(probe, StringComparison.Ordinal))
                .OrderBy(x => x.To - x.From)
                .Select(x => x.Decl)
                .FirstOrDefault();

            if (elsewhere is not null)
                return $"{Quote(find)} does not occur in this declaration, so nothing was changed. It does "
                     + $"occur in '{elsewhere.Name}' ({elsewhere.AstPath}, line {elsewhere.Line}) — edit that "
                     + "one instead.";

            // No declaration owns it, which does not mean it is absent — it may be between declarations, or
            // inside this one but past where the edit reaches, which is what happens to a field whose
            // initialiser runs over several lines. Being told only "not here" leaves the caller to go and look,
            // and looking is the round trip this tool exists to remove. So say where it actually is.
            var hits = LinesContaining(src, probe, LinesToReport);
            if (hits.Count > 0)
                return $"{Quote(find)} does not occur in the part of this declaration the edit covers, so "
                     + $"nothing was changed. It is in this file at {Lines(hits)}. If that is inside this same "
                     + "declaration, the edit window stops short of it — a declaration whose body runs past its "
                     + "anchor (a multi-line initialiser, say) is edited with `substitute file:<path>` instead.";
        }

        return $"{Quote(find)} does not occur in this declaration, so nothing was changed. Indentation is "
             + "ignored when matching, so the difference is in the text itself — re-read the declaration.";
    }

    private static string NotFoundInFile(string src, string find)
    {
        if (NearestMiss(src, 0, src.Length, find) is { } nearest)
            return $"{Quote(find)} does not occur in this file, so nothing was changed. {nearest}";

        return $"{Quote(find)} does not occur in this file, so nothing was changed. Indentation and line endings "
             + "are ignored when matching, so the difference is in the text itself — re-read the file.";
    }

    /// <summary>
    /// For a search of several lines, where the file comes closest to it: the line its first line is on, how
    /// many lines match from there, and the first that does not — the search's version beside the file's.
    /// Null for a one-line search, or when fewer than <paramref name="minimum"/> of its lines match anywhere.
    /// <para>
    /// "Not found" for a ten-line fragment leaves the caller diffing ten lines by eye. Almost always one line
    /// is different — a renamed variable, a comment edited since it was read — and naming it is the next call.
    /// </para>
    /// </summary>
    private static string? NearestMiss(string src, int from, int to, string find, int minimum = 1)
    {
        var pattern = SourceText.BlockOf(find).Select(l => l.Trim()).ToList();
        if (pattern.Count < 2 || pattern[0].Length == 0) return null;

        var lines = LineSpans(src);
        (int Line, int Matched)? best = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var (start, end) = lines[i];
            if (start < from || end > to) continue;
            if (!src[start..end].Contains(pattern[0], StringComparison.Ordinal)) continue;

            var matched = 1;
            while (matched < pattern.Count && i + matched < lines.Count
                   && src[lines[i + matched].Start..lines[i + matched].End].Trim() is var line
                   && (line == pattern[matched]
                       || (matched == pattern.Count - 1 && pattern[matched].Length > 0
                           && line.StartsWith(pattern[matched], StringComparison.Ordinal))))
                matched++;

            if (best is null || matched > best.Value.Matched) best = (i, matched);
        }

        if (best is not { } b || b.Matched < minimum) return null;

        if (b.Matched == pattern.Count)
            return $"Its lines are all at line {b.Line + 1} onwards, but its first line does not end where line "
                 + $"{b.Line + 1} does — a search across several lines must run on from the end of each one.";

        var fileLine = b.Line + b.Matched < lines.Count
            ? src[lines[b.Line + b.Matched].Start..lines[b.Line + b.Matched].End].Trim()
            : null;
        return $"The closest is line {b.Line + 1}: the first {b.Matched} line(s) of the search match there, and "
             + $"line {b.Matched + 1} of the search is {Quote(pattern[b.Matched])} where the file has "
             + (fileLine is null ? "nothing (the text ends)" : $"{Quote(fileLine)} (line {b.Line + b.Matched + 1})")
             + ".";
    }

    /// <summary>At most this many line numbers before the message stops being one.</summary>
    private const int LinesToReport = 4;

    /// <summary>The 1-based lines a fragment occurs on, at most <paramref name="cap"/> of them.</summary>
    private static List<int> LinesContaining(string src, string probe, int cap)
    {
        var lines = new List<int>();
        for (var at = src.IndexOf(probe, StringComparison.Ordinal);
             at >= 0 && lines.Count < cap;
             at = src.IndexOf(probe, at + 1, StringComparison.Ordinal))
        {
            var line = 1;
            for (var i = 0; i < at; i++) if (src[i] == '\n') line++;
            if (lines.Count == 0 || lines[^1] != line) lines.Add(line);
        }
        return lines;
    }

    private static string Lines(List<int> lines) =>
        lines.Count == 1 ? $"line {lines[0]}"
                         : "lines " + string.Join(", ", lines) + (lines.Count == LinesToReport ? " (and more)" : "");

    /// <summary>The offset the 1-based <paramref name="line"/> starts at, clamped to the end of the text.</summary>
    private static int OffsetOfLine(string src, int line)
    {
        var at = 0;
        for (var n = 1; n < line && at < src.Length; n++)
        {
            var next = src.IndexOf('\n', at);
            if (next < 0) return src.Length;
            at = next + 1;
        }
        return Math.Min(at, src.Length);
    }

    // ── Verification ────────────────────────────────────────────────────────

    /// <summary>
    /// Whether the result is safe to hand back, or why not. The universal check is that the text still
    /// parses: an edit that produces a syntax error must not be applied, because the next tool to read that
    /// file sees an error node and every declaration in it disappears.
    /// </summary>
    private static string? Verify(string grammar, string updated, string original, string astPath, Op op,
                                  string name, string? renameTo, DeclarationAnchor before,
                                  CodeStructureExtractor extractor, DeclarationAnchors anchors)
    {
        // "Worse than it was", not "not perfect": text that already fails to parse is not this edit's fault,
        // and refusing to touch it would make the one tool that could fix it unusable.
        if (extractor.Extract(grammar, updated).ParseFailed
            || (anchors.ParsesCleanly(grammar, original) && !anchors.ParsesCleanly(grammar, updated)))
            return Unparseable("The edit", grammar, updated, anchors);

        switch (op)
        {
            // Counted, not resolved by path: deleting one of three overloads renumbers the survivors, so the
            // path that named the deleted one resolves again straight away and a correct delete looked
            // half-applied. What actually has to be true is that one fewer declaration carries the name.
            case Op.Delete when Named(extractor.Extract(grammar, updated), name)
                                >= Named(extractor.Extract(grammar, original), name):
                return $"'{name}' is still declared after the delete — refusing a half-applied edit.";

            case Op.Rename:
                if (extractor.ResolveSpan(grammar, updated, astPath) is not null)
                    return $"'{name}' is still declared under its old path after the rename.";
                if (SpanOf(extractor.Extract(grammar, updated), renameTo!) is null)
                    return $"No declaration named '{renameTo}' exists after the rename.";
                break;

            // The whole promise of these two is that the other half is untouched, so it is checked rather
            // than trusted: a caller who supplies a body as a "signature" would otherwise land a mangled file.
            case Op.Signature:
                if (Part(grammar, updated, astPath, name, x => x.BodyStart, x => x.BodyEnd) is not { } newBody
                    || newBody != original[before.BodyStart!.Value..before.BodyEnd!.Value])
                    return "The body changed while replacing the signature, so the edit was not applied. The "
                         + "replacement should be the signature alone, with no body.";
                break;

            case Op.Body:
                if (Part(grammar, updated, astPath, name, x => x.Start, x => x.BodyStart) is not { } newHeader
                    || newHeader.TrimEnd() != original[before.Start..before.BodyStart!.Value].TrimEnd())
                    return "The signature changed while replacing the body, so the edit was not applied. The "
                         + "replacement should be the body alone, braces included.";
                break;
        }
        return null;
    }

    /// <summary>The refusal for an edit whose result does not parse, naming the line it breaks on and what is there.</summary>
    private static string Unparseable(string what, string grammar, string updated, DeclarationAnchors anchors)
    {
        if (anchors.FirstError(grammar, updated) is not { } at) return $"{what} would leave the file unparseable, so it has not been applied.";

        var lines = updated.Split('\n');
        var text  = at.Line <= lines.Length ? lines[at.Line - 1].Trim() : "";
        return $"{what} would leave the file unparseable - it stops parsing at line {at.Line}, column {at.Column}: "
             + $"`{(text.Length > 120 ? text[..119] + "…" : text)}` - so it has not been applied.";
    }

    /// <summary>
    /// Re-finds the declaration in the edited text and returns one of its parts, for a before/after
    /// comparison.
    /// <para>
    /// The path is what identifies it, and the name is only the fallback for when the edit moved it. Asking by
    /// name first was wrong for the two cases where a name is not unique: a constructor carries its type's
    /// name, so the lookup returned the whole CLASS and its body never matched — <c>signature</c> and
    /// <c>body</c> each refused a correct edit to a constructor, with mirror-image messages. Overloads collide
    /// the same way, all of them answering to one name.
    /// </para>
    /// </summary>
    private static string? Part(string grammar, string updated, string astPath, string name,
                                Func<DeclarationAnchor, int?> from, Func<DeclarationAnchor, int?> to)
    {
        var extractor = new CodeStructureExtractor();
        var span      = extractor.ResolveSpan(grammar, updated, astPath)
                     ?? SpanOf(extractor.Extract(grammar, updated), name);
        if (span is not { } at) return null;

        var anchor = new DeclarationAnchors().Find(grammar, updated, name, at.Line, at.EndLine);
        if (anchor is null) return null;

        var a = from(anchor);
        var b = to(anchor);
        return a is null || b is null ? null : updated[a.Value..b.Value];
    }

    /// <summary>How many declarations carry <paramref name="name"/> — one per overload.</summary>
    private static int Named(CodeOutline outline, string name) =>
        outline.Types.Count(t => t.Name == name)
      + outline.Types.Sum(t => t.Members.Count(m => m.Name == name))
      + outline.TopLevel.Count(m => m.Name == name);

    private static (int Line, int EndLine)? SpanOf(CodeOutline outline, string name)
    {
        foreach (var type in outline.Types)
        {
            if (type.Name == name) return (type.Line, type.EndLine);
            foreach (var member in type.Members)
                if (member.Name == name) return (member.Line, member.EndLine);
        }
        foreach (var member in outline.TopLevel)
            if (member.Name == name) return (member.Line, member.EndLine);
        return null;
    }

    // ── Text mechanics ──────────────────────────────────────────────────────

    /// <summary>
    /// Caller text, re-indented to its destination and given the destination's line endings.
    /// <para>
    /// <paramref name="indentFirst"/> is false when the splice starts part-way along a line — replacing a
    /// declaration begins after the indentation already sitting in front of it, so indenting the first line
    /// again would double it. Every later line does begin a fresh line, and does need it.
    /// </para>
    /// <para>
    /// <b>A single line that arrives with leading whitespace is kept exactly as written.</b> It is the one
    /// payload whose indentation can only be intent: with no second line there is no relative shape for it to
    /// describe, so the only thing it can mean is "put it here". That is what makes an aligned continuation
    /// (<c>+ "…"</c> under the <c>=</c> it belongs to) expressible at all — re-indenting it to the statement's
    /// own depth, as every other payload wants, is precisely wrong for that one. Written flush-left it is
    /// re-indented like anything else, so the ordinary case is untouched.
    /// </para>
    /// <para>
    /// A MULTI-line block keeps the old rule even when its lines are indented, because there the common indent
    /// is an artefact of wherever the block was lifted from and the shape BETWEEN the lines is what carries the
    /// meaning — which <see cref="SourceText.Reindent"/> preserves either way. Only the single-line case is
    /// ambiguous, so only it changed.
    /// </para>
    /// </summary>
    /// <param name="commonFromSecond">Measure the block's own margin from its second line on, leaving the first
    /// as written — for a block that begins part-way along a line and was written with the indentation its
    /// later lines have in the file, where the first line's lack of any says nothing.</param>
    private static string Block(string text, string indent, string newline, bool indentFirst = true,
                                bool commonFromSecond = false)
    {
        var block = SourceText.BlockOf(text);

        if (block is [var only] && only.Length > 0 && (only[0] == ' ' || only[0] == '\t'))
            // When the splice begins part-way along a line, the destination's indentation is already in the
            // file in front of it — so drop that much of what the caller wrote and let the two add up to
            // exactly the line they asked for, rather than to both.
            return !indentFirst && only.StartsWith(indent, StringComparison.Ordinal) ? only[indent.Length..] : only;

        if (commonFromSecond && block.Count > 1)
            return string.Join(newline, [block[0], .. SourceText.Reindent([.. block.Skip(1)], indent)]);

        var lines = SourceText.Reindent(block, indent);
        if (!indentFirst && lines.Count > 0 && lines[0].StartsWith(indent, StringComparison.Ordinal))
            lines = [lines[0][indent.Length..], .. lines.Skip(1)];
        return string.Join(newline, lines);
    }

    private static string Splice(string src, int from, int to, string replacement) =>
        src[..from] + replacement + src[to..];

    /// <summary>
    /// How this type indents its members, taken from the first member it already has. Measuring beats
    /// inferring a file-wide indent unit and adding it: a nested type, a member inside a namespace block and
    /// a top-level one all sit at different depths, and the existing members are the only thing that knows.
    /// <para>
    /// It reads the first member's own line, not "the first non-blank line inside the braces" — those are
    /// the same thing until the body is empty, where the latter finds the closing <c>}</c> and reports an
    /// indent of nothing, which is how an appended member ended up flush-left.
    /// </para>
    /// Null when the body is empty, which is the one case with nothing to measure.
    /// </summary>
    private static string? MemberIndent(string src, DeclarationAnchor type) =>
        type.BodyContentStart is { } first
            ? src[LineStart(src, first)..Math.Clamp(first, 0, src.Length)] is { } lead
              && lead.Trim().Length == 0 ? lead : SourceText.IndentOf(src[LineStart(src, first)..])
            : null;

    /// <summary>Whether only indentation separates <paramref name="offset"/> from the start of its line — the
    /// test for whether a splice there begins a line or continues one.</summary>
    private static bool AtLineStart(string src, int offset) =>
        src[LineStart(src, offset)..Math.Clamp(offset, 0, src.Length)].Trim().Length == 0;

    /// <summary>The indentation of the line <paramref name="offset"/> sits on — what an edit there must match.</summary>
    private static string IndentAt(string src, int offset)
    {
        var start = LineStart(src, offset);
        var i     = start;
        while (i < src.Length && i < offset && (src[i] == ' ' || src[i] == '\t')) i++;
        return src[start..i];
    }

    private static int LineStart(string src, int offset)
    {
        var i = Math.Clamp(offset, 0, src.Length);
        while (i > 0 && src[i - 1] != '\n') i--;
        return i;
    }

    /// <summary>The offset of the last character of the line <paramref name="offset"/> ends on, newline included.</summary>
    private static int LineEndInclusive(string src, int offset)
    {
        var i = Math.Clamp(offset, 0, src.Length);
        while (i < src.Length && src[i] != '\n') i++;
        return Math.Min(i, Math.Max(src.Length - 1, 0));
    }

    /// <summary>Whether the line beginning at <paramref name="at"/> is blank, and where it ends.</summary>
    private static bool BlankLine(string src, int at, out int end)
    {
        end = at;
        if (at >= src.Length) return false;
        var i = at;
        while (i < src.Length && src[i] != '\n') { if (src[i] is not (' ' or '\t' or '\r')) return false; i++; }
        end = Math.Min(i, src.Length - 1);
        return true;
    }

    /// <summary>The start offset of the line before <paramref name="at"/> when that line is blank.</summary>
    private static int? PrecedingBlankLine(string src, int at)
    {
        if (at <= 0) return null;
        var start = LineStart(src, at - 1);
        return src[start..(at - 1)].Trim().Length == 0 ? start : null;
    }

    private static bool BlankBefore(string src, int at)
    {
        if (at <= 0) return true;                       // the start of the file counts as separated
        var previous = LineStart(src, at - 1);
        return src[previous..(at - 1)].Trim().Length == 0;
    }

    private static int Occurrences(string haystack, string needle)
    {
        int n = 0, i = 0;
        while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
        return n;
    }

    private static string ReplaceFirst(string haystack, string needle, string replacement)
    {
        var at = haystack.IndexOf(needle, StringComparison.Ordinal);
        return at < 0 ? haystack : haystack[..at] + replacement + haystack[(at + needle.Length)..];
    }

    private static string Quote(string s) => "\"" + s.Replace("\n", "\\n") + "\"";

    private static string Describe(Op op) => op switch
    {
        Op.Replace => "replace",   Op.Delete       => "delete",        Op.Signature  => "re-sign",
        Op.Body    => "re-body",   Op.Rename       => "rename",        Op.Doc        => "document",
        Op.Append  => "append to", Op.InsertBefore => "insert before", Op.Substitute => "substitute in",
        Op.Import  => "import",    Op.SetAttribute => "set attribute on", Op.RemoveAttribute => "remove attribute from",
        _          => "insert after",
    };

    // ── Diff ────────────────────────────────────────────────────────────────

    /// <summary>The changed region, found by trimming the common head and tail. The edit's own offsets would
    /// be cheaper, but a hunk derived from the two texts cannot disagree with what will be written.</summary>
    public static Hunk HunkOf(string before, string after)
    {
        var a = SourceText.Of(before).Lines;
        var b = SourceText.Of(after).Lines;

        var head = 0;
        while (head < a.Count && head < b.Count && a[head] == b[head]) head++;

        var tail = 0;
        while (tail < a.Count - head && tail < b.Count - head
               && a[a.Count - 1 - tail] == b[b.Count - 1 - tail]) tail++;

        return new Hunk(head + 1,
                        [.. a.Skip(head).Take(a.Count - head - tail)],
                        [.. b.Skip(head).Take(b.Count - head - tail)]);
    }
}
