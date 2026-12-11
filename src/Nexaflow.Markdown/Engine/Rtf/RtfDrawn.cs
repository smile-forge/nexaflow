using System.Collections.Generic;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;

namespace Nexaflow.Markdown.Engine.Rtf;

/// <summary>What a piece of an RTF document is to an edit.</summary>
internal enum RtfPieceKind
{
    /// <summary>Characters drawn as they are written, any of which can be taken alone.</summary>
    Letters,

    /// <summary>Something drawn that goes whole: a character written as a code, a tab, a line broken, a picture.</summary>
    Whole,

    /// <summary>The end of a paragraph, which taken joins the paragraph to the next.</summary>
    Mark,

    /// <summary>The end of a table's cell or row, which no edit takes: what is left would not be a table.</summary>
    Stop,
}

/// <summary>
/// One piece of an RTF document an edit can take or write beside: what it is, the stretch of source it is written as, the part it
/// was read from, and what it reads as.
/// </summary>
internal readonly record struct RtfPiece(RtfPieceKind Kind, int Start, int End, ContentPart Part, string Reads)
{
    /// <summary>How the characters it is drawn in are set — plain, where nothing set them otherwise.</summary>
    public TextLook Look
    {
        get
        {
            for (var up = this.Part; up is not null; up = up.Parent)
                if (up.Kind == MarkdownKinds.Styled && up.Node.Fact(MarkdownRoles.Typeset)?.Held is TextLook look) return look;

            return TextLook.Plain;
        }
    }
}

/// <summary>
/// An RTF document as the pieces an edit takes: what is drawn, and the ends of paragraphs, cells and rows — everything else in it
/// machinery that no edit touches, which is what keeps a document's groups balanced and its formatting where it was.
///
/// <para>
/// <strong>Read from the tree the parser read</strong>, which keeps every character at its offset (<see cref="RtfParser"/>): a word
/// written as itself is its letters, a character written as a code — <c>\'e9</c>, <c>\u233?</c> and what stands in after it — goes
/// whole, and a run of codes that spells fewer characters than it has codes, a character of a double-byte code page, goes as one.
/// </para>
/// </summary>
internal static class RtfDrawn
{
    /// <summary>The pieces of <paramref name="root"/> that any of the source from <paramref name="from"/> to <paramref name="to"/> is written in, in order.</summary>
    public static List<RtfPiece> Within(ContentPart root, int from, int to)
    {
        var pieces = new List<RtfPiece>();
        Gather(root, from, to, pieces);

        return pieces;
    }

    /// <summary>The last piece of <paramref name="root"/> that starts before <paramref name="offset"/>, or null where none does.</summary>
    public static RtfPiece? Before(ContentPart root, int offset)
    {
        if (root.Derived || root.Start >= offset) return null;

        if (Pieces(root) is { } own)
        {
            for (var at = own.Count - 1; at >= 0; at--)
                if (own[at].Start < offset) return own[at];

            return null;
        }

        for (var at = root.Children.Count - 1; at >= 0; at--)
            if (Before(root.Children[at], offset) is { } found) return found;

        return null;
    }

    /// <summary>The first piece of <paramref name="root"/> that ends after <paramref name="offset"/>, or null where none does.</summary>
    public static RtfPiece? After(ContentPart root, int offset)
    {
        if (root.Derived || root.End <= offset) return null;

        if (Pieces(root) is { } own)
        {
            foreach (var piece in own)
                if (piece.End > offset) return piece;

            return null;
        }

        foreach (var child in root.Children)
            if (After(child, offset) is { } found) return found;

        return null;
    }

    /// <summary>Whether <paramref name="offset"/> is written inside a part of <paramref name="kind"/> — a link's words, say.</summary>
    public static bool Inside(ContentPart root, int offset, string kind)
    {
        for (var part = root; part is not null;)
        {
            if (part.Kind == kind && part != root) return true;

            ContentPart? inner = null;
            foreach (var child in part.Children)
                if (!child.Derived && child.Start < offset && offset < child.End) { inner = child; break; }

            part = inner;
        }

        return false;
    }

    private static void Gather(ContentPart part, int from, int to, List<RtfPiece> into)
    {
        if (part.Derived || part.End <= from || part.Start >= to) return;

        if (Pieces(part) is { } own)
        {
            foreach (var piece in own)
                if (piece.End > from && piece.Start < to) into.Add(piece);

            return;
        }

        foreach (var child in part.Children) Gather(child, from, to, into);
    }

    /// <summary>
    /// The pieces <paramref name="part"/> is, where it is drawn or ends a paragraph — none, where it is machinery — or null where it
    /// only holds other parts.
    /// </summary>
    private static IReadOnlyList<RtfPiece>? Pieces(ContentPart part)
    {
        switch (part.Kind)
        {
            case MarkdownKinds.Word when part.Children.Count == 0:
                return [new RtfPiece(RtfPieceKind.Letters, part.Start, part.End, part, part.Text)];

            case MarkdownKinds.Tab:
                return [new RtfPiece(RtfPieceKind.Whole, part.Start, part.End, part, "\t")];

            case MarkdownKinds.Break:
                return [new RtfPiece(RtfPieceKind.Whole, part.Start, part.End, part, RtfSpelling.LineBreak.ToString())];

            case MarkdownKinds.Image:
                return [new RtfPiece(RtfPieceKind.Whole, part.Start, part.End, part, string.Empty)];

            case MarkdownKinds.Encoded:
                return Coded(part);
        }

        if (part.Children.Count > 0) return null;

        return part.Role == Roles.Name && Ending(part.Text) is { } ends ? [new RtfPiece(ends, part.Start, part.End, part, ends == RtfPieceKind.Mark ? "\n" : string.Empty)] : [];
    }

    /// <summary>
    /// A run of characters written as codes, as the pieces it is taken in: each code with whatever stands in after it, or the whole run
    /// where it spells fewer characters than it has codes.
    /// </summary>
    private static IReadOnlyList<RtfPiece> Coded(ContentPart run)
    {
        var decoded = run.Node.Fact(MarkdownRoles.Decoded)?.Held as string ?? string.Empty;
        var codes = new List<(int Start, int End)>();

        foreach (var child in run.Children)
        {
            if (child.Derived || child.Role == Roles.Silent) continue;

            // Anything else in it — a symbol field's braces and instruction — is a run read whole.
            if (child.Role != Roles.Element || child.Children.Count > 0) return [Whole(run, decoded)];

            // Bytes written as themselves are a character each; any other code is one.
            if (child.Kind == RtfKinds.Data)
                for (var at = child.Start; at < child.End; at++) codes.Add((at, at + 1));
            else
                codes.Add((child.Start, child.End));
        }

        if (codes.Count == 0 || codes.Count != decoded.Length) return [Whole(run, decoded)];

        var pieces = new List<RtfPiece>(codes.Count);

        for (var at = 0; at < codes.Count; at++)
        {
            // What stands in after a code, up to the next one, goes with it; a character of two halves goes as one.
            var halves = char.IsHighSurrogate(decoded[at]) && at + 1 < codes.Count && char.IsLowSurrogate(decoded[at + 1]) ? 2 : 1;
            var end = at + halves < codes.Count ? codes[at + halves].Start : run.End;

            pieces.Add(new RtfPiece(RtfPieceKind.Whole, codes[at].Start, end, run, decoded.Substring(at, halves)));
            at += halves - 1;
        }

        return pieces;
    }

    private static RtfPiece Whole(ContentPart run, string decoded) => new(RtfPieceKind.Whole, run.Start, run.End, run, decoded);

    /// <summary>What a control word ends, where it ends anything: a paragraph — or a page or section, which ends one too — or a cell or a row.</summary>
    private static RtfPieceKind? Ending(string written)
    {
        if (written.Length < 2 || written[0] != '\\') return null;
        if (written[1] is '\r' or '\n') return RtfPieceKind.Mark;

        var end = 1;
        while (end < written.Length && char.IsAsciiLetter(written[end])) end++;

        return written[1..end] switch
        {
            "par" or "sect" or "page" => RtfPieceKind.Mark,
            "cell" or "nestcell" or "row" or "nestrow" => RtfPieceKind.Stop,
            _ => null,
        };
    }
}
