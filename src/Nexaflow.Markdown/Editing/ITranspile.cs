using System;
using System.Collections.Generic;
using System.Linq;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// How a source's parser writes to it — the one way anything is written to a source.
///
/// <para>
/// The engine holds a parser for each source it shows, and hands it every change: the answer a gesture handler gave, the one the
/// engine made itself for an ordinary key, a page's or an assistant's edit, a step taken back or written again. The parser writes it
/// as its language spells it — or refuses it, and nothing is written — and reads again what the change reached. Characters are never
/// spliced into a source by anything else.
/// </para>
/// <para>
/// <strong>As given, unless the language spells it otherwise.</strong> Almost every change already is what the language would write — a
/// character put where the caret is, a character taken back. A parser spells differently only where its own spelling gets in the way:
/// a quote that has to go in as an entity code, a bracket that would close what it was written inside, a letter that cannot go in a
/// number at all.
/// </para>
/// <para>
/// <strong>The caret is not the parser's.</strong> It is told where the caret stands, and says what it wrote; where the caret goes after
/// that is for whoever keeps it.
/// </para>
/// </summary>
public interface ITranspile
{
    /// <summary>The source as it now stands.</summary>
    ContentDocument Source { get; }

    /// <summary>
    /// Writes <paramref name="change"/> into the source, as its language spells it, with the caret standing at <paramref name="caret"/>,
    /// and reads again what it reached — or null where the language refuses it, or it writes nothing, and nothing is written.
    /// </summary>
    SourceRewrite? Rewrite(ContentChange change, int caret);
}

/// <summary>
/// What a change came to, written: the change as the source spells it — a write for each one asked for, in the same places — the change
/// that takes it back, and the version of the source it made.
/// </summary>
public sealed record SourceRewrite(ContentChange Written, ContentChange Inverse, ContentDocument Source);

/// <summary>The walk every spelling shares: which characters a language writes differently is its own business.</summary>
public static class Transpiles
{
    /// <summary>
    /// <paramref name="change"/> with every write that holds words as the reader means them spelled by <paramref name="spelled"/> — or null
    /// where any of them cannot be written where it is going at all. A write that is already source goes as it stands, and every write
    /// stays where it was asked for: spelling changes what is written, never where.
    /// </summary>
    public static ContentChange? Spelling(ContentChange change, Func<ContentPart, string, int, string?> spelled)
    {
        if (!change.Writes.Any(write => write.Meant)) return change;

        var writes = new List<ContentWrite>(change.Writes.Count);

        foreach (var write in change.Writes)
        {
            if (!write.Meant) { writes.Add(write); continue; }
            if (spelled(write.Part!, write.Text, write.Start) is not { } said) return null;

            writes.Add(new ContentWrite(write.Start, write.Length, said) { Part = write.Part });
        }

        return change with { Writes = writes };
    }

    /// <summary>
    /// The same, for a language whose spelling is the same wherever the words land.
    ///
    /// <para>
    /// Which is almost every one of them: a percent sign comments out a formula wherever it is written, and a quote
    /// closes a label wherever it is written. Prose is the exception, because the constructs it reads at the start of a
    /// line it reads nowhere else.
    /// </para>
    /// </summary>
    public static ContentChange? Spelling(ContentChange change, Func<ContentPart, string, string?> spelled) =>
        Spelling(change, (part, text, _) => spelled(part, text));
}
