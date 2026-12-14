using System;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// Where Ctrl+Left and Ctrl+Right take a caret, and how much Ctrl+Backspace and Ctrl+Delete take out: to the next start of a word, a run
/// of punctuation, or a line — as a text editor moves by words.
///
/// <para>
/// <strong>Only the caret's line is read</strong>, a character at a time from the caret outward, so a step costs what the word it
/// crosses holds however long the document or the line is. A line's end is a stop of its own: from it the next step goes to the start
/// of the next line, and back from a line's start to the end of the one before. Read from what was read of the content where it is shown
/// (a <see cref="ContentPart"/>), or from the document itself where an assistive reader asks of it.
/// </para>
/// </summary>
public static class ContentWordEdges
{
    /// <summary>What a character is to a step by words: part of a word, space, or punctuation.</summary>
    private enum Sort
    {
        Word,
        Space,
        Mark,
    }

    /// <summary>What a step by words reads: the characters of a stretch, and the line holding a place in it.</summary>
    private interface IWordCharacters
    {
        int Start { get; }

        int End { get; }

        char At(int offset);

        (int Start, int End) LineAt(int offset);
    }

    /// <summary>The characters of a document.</summary>
    private readonly struct InDocument(ContentDocument document) : IWordCharacters
    {
        public int Start => 0;

        public int End => document.Length;

        public char At(int offset) => document[offset];

        public (int Start, int End) LineAt(int offset) => document.LineAt(offset);
    }

    /// <summary>The characters a part was read from, as it prints them.</summary>
    private readonly struct InTree(ContentPart root) : IWordCharacters
    {
        public int Start => root.Start;

        public int End => root.End;

        public char At(int offset) => root.PrintedCharAt(offset);

        public (int Start, int End) LineAt(int offset) => root.PrintedLineAround(offset);
    }

    /// <summary>Where a step by words from <paramref name="offset"/> of <paramref name="document"/> lands, forward or back.</summary>
    public static int Next(ContentDocument document, int offset, bool forward) => Next(new InDocument(document), offset, forward);

    /// <summary>Where a step by words from <paramref name="offset"/> lands, forward or back, in what <paramref name="root"/> was read from.</summary>
    public static int Next(ContentPart root, int offset, bool forward) => Next(new InTree(root), offset, forward);

    private static int Next<T>(T text, int offset, bool forward) where T : IWordCharacters
    {
        offset = Math.Clamp(offset, text.Start, text.End);
        var (start, end) = text.LineAt(offset);

        return forward ? Forward(text, offset, end) : Back(text, offset, start);
    }

    private static int Forward<T>(T text, int offset, int end) where T : IWordCharacters
    {
        // At the end of a line, the step is over its line break.
        if (offset >= end) return offset >= text.End ? offset : AfterBreak(text, offset);

        var at = offset;
        var sort = Of(text.At(at));

        if (sort != Sort.Space)
            while (at < end && Of(text.At(at)) == sort) at++;

        while (at < end && Of(text.At(at)) == Sort.Space) at++;

        return at;
    }

    private static int Back<T>(T text, int offset, int start) where T : IWordCharacters
    {
        // At the start of a line, the step is back over the line break in front of it.
        if (offset <= start) return offset <= text.Start ? text.Start : BeforeBreak(text, offset);

        var at = offset;
        while (at > start && Of(text.At(at - 1)) == Sort.Space) at--;
        if (at == start) return at;

        var sort = Of(text.At(at - 1));
        while (at > start && Of(text.At(at - 1)) == sort) at--;

        return at;
    }

    private static int AfterBreak<T>(T text, int offset) where T : IWordCharacters =>
        text.At(offset) == '\r' && offset + 1 < text.End && text.At(offset + 1) == '\n' ? offset + 2 : offset + 1;

    private static int BeforeBreak<T>(T text, int offset) where T : IWordCharacters =>
        text.At(offset - 1) == '\n' && offset - 2 >= text.Start && text.At(offset - 2) == '\r' ? offset - 2 : offset - 1;

    private static Sort Of(char character) =>
        char.IsLetterOrDigit(character) || character == '_' ? Sort.Word
        : char.IsWhiteSpace(character) ? Sort.Space
        : Sort.Mark;
}
