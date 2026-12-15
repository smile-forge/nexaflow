using System.Collections.Generic;

using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// One thing a source comes to, as its language counts it: what is counted — the key of the words a reader reads it by — and how many.
/// </summary>
/// <param name="What">What is counted, as the key of the words that say so in the reader's language.</param>
/// <param name="Count">How many.</param>
public sealed record SourceStat(string What, long Count);

/// <summary>
/// What a source comes to, as its language counts it — what an editor's footer shows: the characters and lines of text, the words of a
/// document, the nodes of a flowchart. Asked of the source's parser (<see cref="SourceParser.Stats"/>), which alone reads the source.
/// </summary>
/// <param name="Said">Each thing counted, in the order the language says them.</param>
public sealed record SourceStats(IReadOnlyList<SourceStat> Said)
{
    /// <summary>The characters a source holds.</summary>
    public const string Characters = "Markdown.Stats.Characters";

    /// <summary>The lines a source holds.</summary>
    public const string Lines = "Markdown.Stats.Lines";

    /// <summary>The words a source holds, or a document draws.</summary>
    public const string Words = "Markdown.Stats.Words";

    /// <summary>The paragraphs a document draws.</summary>
    public const string Paragraphs = "Markdown.Stats.Paragraphs";

    /// <summary>The line the caret stands on, counting from one.</summary>
    public const string Line = "Markdown.Stats.Line";

    /// <summary>What any source comes to as characters: the line the caret is on at <paramref name="caret"/>, its lines, and its characters.</summary>
    public static SourceStats OfCharacters(ContentDocument source, int caret) =>
        new([new SourceStat(Line, source.LineOf(System.Math.Clamp(caret, 0, source.Length)) + 1), new SourceStat(Lines, source.LineCount), new SourceStat(Characters, source.Length)]);
}
