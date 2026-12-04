using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nexaflow.Syntax;

/// <summary>
/// The parts of <see cref="StructuralEdit"/> a move is made of. A move is two edits, and only the first is new: lift the
/// declaration out of its file, then place it with an ordinary <see cref="StructuralEdit.Op.Append"/> or
/// <see cref="StructuralEdit.Op.InsertAfter"/> — or as the body of a new file. Keeping it to those pieces is what gives
/// a move the same guarantees every other edit has, since each half is resolved against the parse and re-verified.
/// </summary>
public static partial class StructuralEdit
{
    /// <summary>A declaration lifted out of its file.</summary>
    /// <param name="Remaining">The file without it, exactly as <see cref="Op.Delete"/> would leave it.</param>
    /// <param name="Declaration">The declaration as it stood — doc comment and attributes included, at its original
    /// indentation, which every placing operation sets aside and replaces with its destination's.</param>
    /// <param name="AstPath">The path it was found at, which differs from the one asked for when it had moved.</param>
    /// <param name="IsType">Whether it is a type rather than a member — what decides where it can go.</param>
    public sealed record Taken(string Remaining, string Declaration, string AstPath, bool IsType,
                               IReadOnlyList<string> Notes);

    /// <summary>
    /// Lifts the declaration <paramref name="astPath"/> names out of <paramref name="source"/>. Returns why not when it
    /// cannot be found, or when this kind of file has no declarations to move.
    /// </summary>
    public static (Taken? Taken, string? Error) Take(string grammarId, string source, string astPath, string expectedName)
    {
        if (string.IsNullOrEmpty(grammarId))
            return (null, "No tree-sitter grammar covers this file, so nothing in it can be lifted out and verified.");
        if (TreeSitterLanguages.IsXml(grammarId))
            return (null, "Moving an XML element is not supported: insert it where it belongs, then delete it here.");

        var notes     = new List<string>();
        var extractor = new CodeStructureExtractor();
        if (Resolve(grammarId, source, ref astPath, expectedName, extractor, notes, out var span) is { } unresolved)
            return (null, unresolved);

        var anchor = new DeclarationAnchors().Find(grammarId, source, expectedName, span.Line, span.EndLine);
        if (anchor is null)
            return (null, $"The parser found no declaration named '{expectedName}' at line {span.Line}. Refusing to "
                        + "move it on position alone.");

        var removed = Apply(grammarId, source, astPath, expectedName, Op.Delete, null);
        if (!removed.Ok || removed.NewText is null) return (null, removed.Message);

        var from        = LineStart(source, anchor.TriviaStart);
        var to          = Math.Min(LineEndInclusive(source, anchor.End) + 1, source.Length);
        var declaration = source[from..to].TrimEnd('\r', '\n');
        var isType      = astPath.Split('/')[^1].StartsWith("T:", StringComparison.Ordinal);

        return (new Taken(removed.NewText, declaration, astPath, isType, [.. notes, .. removed.Notes]), null);
    }

    /// <summary>
    /// The text of a new file for <paramref name="declaration"/>, moved out of <paramref name="source"/>: the source
    /// file's imports and, in C#, its namespace, so the declaration arrives with what it was written against rather
    /// than as a file that fails to compile for want of a <c>using</c>.
    /// </summary>
    public static string NewFileFor(string grammarId, string source, string declaration, string newline)
    {
        var parts = new List<string>();

        if (new DeclarationAnchors().ImportRegion(grammarId, source).LastImportEnd is { } end)
            parts.Add(string.Join(newline, SourceText.Of(source[..(LineEndInclusive(source, end) + 1)]).Lines).TrimEnd());

        if (NamespaceOf(grammarId, source) is { } ns) parts.Add($"namespace {ns};");

        parts.Add(Block(declaration, "", newline));
        return string.Join(newline + newline, parts) + newline;
    }

    /// <summary>
    /// <paramref name="declaration"/>, a C# type lifted out of the type it was nested in, as it has to be written at the top
    /// of a file, and what that changed — null when nothing did. A type at the top of a file is <c>public</c> or
    /// <c>internal</c>: <c>private</c>, <c>protected</c> and <c>private protected</c> become <c>internal</c>, the nearest the
    /// top level comes; <c>protected internal</c> becomes <c>public</c>, which it already was to its assembly and to every
    /// type derived from its own, so every use of it still compiles; and <c>new</c>, which hides an inherited member, goes,
    /// since a file inherits nothing. Another language, or a declaration that does not parse, comes back as it was.
    /// </summary>
    public static (string Declaration, string? Note) AtTopLevel(string grammarId, string declaration)
    {
        if (grammarId != "c-sharp") return (declaration, null);

        using var highlighter = CodeHighlighter.TryCreate(grammarId);
        if (highlighter is null) return (declaration, null);

        List<(int Start, int End, string Word)>? modifiers;
        try
        {
            modifiers = highlighter.WithParseTree(declaration, root =>
                root.NamedChildren.FirstOrDefault(n => n.Type.EndsWith("_declaration", StringComparison.Ordinal)) is { } type
                    ? type.NamedChildren.Where(c => c.Type == "modifier").Select(c => (c.StartIndex, c.EndIndex, c.Text)).ToList()
                    : null);
        }
        catch { return (declaration, null); }
        if (modifiers is null) return (declaration, null);

        var access  = modifiers.Where(m => m.Word is "public" or "internal" or "protected" or "private").ToList();
        var hiding  = modifiers.Where(m => m.Word == "new").ToList();
        var written = string.Join(' ', access.Select(m => m.Word));
        var now     = written switch
        {
            "" or "public" or "internal"                  => written,
            "protected internal" or "internal protected" => "public",
            _                                             => "internal",
        };
        if (now == written && hiding.Count == 0) return (declaration, null);

        // The first access modifier becomes the one the top level allows; every other one, and new, goes with the space after
        // it. Made from the end, so each change leaves the offsets before it as they were.
        var changes = access.Skip(1).Concat(hiding).Select(m => (m.Start, m.End, Put: (string?)null)).ToList();
        if (now != written) changes.Add((access[0].Start, access[0].End, now));

        var text = new System.Text.StringBuilder(declaration);
        foreach (var (start, end, put) in changes.OrderByDescending(c => c.Start))
        {
            if (put is not null)
            {
                text.Remove(start, end - start).Insert(start, put);
                continue;
            }
            var through = end;
            while (through < text.Length && text[through] is ' ' or '\t') through++;
            text.Remove(start, through - start);
        }

        var notes = new List<string>();
        if (now != written) notes.Add($"a type at the top of a file cannot be {written}, so it is {now}");
        if (hiding.Count > 0) notes.Add("its new is gone, as there is nothing at the top of a file for it to hide");
        return (text.ToString(), string.Join("; ", notes) + ".");
    }

    /// <summary>The namespace a C# file declares, file-scoped or block — null for another language, or for none.</summary>
    public static string? NamespaceOf(string grammarId, string source)
    {
        if (grammarId != "c-sharp") return null;

        var declared = Regex.Match(source, @"^[ \t]*namespace[ \t]+([\w.@]+)[ \t]*(;|\{|\r?$)", RegexOptions.Multiline);
        return declared.Success ? declared.Groups[1].Value : null;
    }

    /// <summary>
    /// Whether a C# file holds nothing but imports, a file-scoped namespace and comments — what a file is reduced to
    /// once the only declaration in it has moved out, and so a file with nothing left worth keeping. Anything else at
    /// all (a block namespace, an assembly attribute, a directive) counts as content, so a file is only ever judged
    /// empty when it plainly is.
    /// </summary>
    public static bool IsEmptyShell(string grammarId, string text)
    {
        if (grammarId != "c-sharp") return false;

        foreach (var line in SourceText.Of(text).Lines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal)) continue;
            if (Regex.IsMatch(trimmed, @"^(global\s+)?using\s[^;]*;$")) continue;
            if (Regex.IsMatch(trimmed, @"^namespace\s+[\w.@]+\s*;$")) continue;
            return false;
        }
        return true;
    }

    /// <summary>The declarations at the top of a file — the ones not inside a type — in document order.</summary>
    public static IReadOnlyList<Declaration> TopLevelDeclarations(string grammarId, string source) =>
        [.. Declarations(grammarId, source).Where(d => !d.AstPath.Contains('/', StringComparison.Ordinal))];
}
