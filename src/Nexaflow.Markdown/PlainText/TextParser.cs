using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Lines;

namespace Nexaflow.Markdown.PlainText;

/// <summary>
/// Plain text, read: its lines, each one run of what is written on it and its line end (<see cref="LineStretches"/>). A line is set as one run, so it
/// is held as one: a piece for every word of a document would cost a node, a part and a string each, for nothing that asks for them.
///
/// <para>
/// Nothing in it is anything but characters: no grammar, nothing that opens and closes. So it is read a stretch at a time as everything
/// read line by line is, read again from the lines a change reached, and its lines are grouped by how many (<see cref="LinesGrouped"/>).
/// </para>
/// </summary>
public static class TextParser
{
    /// <summary>The name a tree of plain text is known by (<see cref="BlockNode"/>), and the word a fence of it is written under.</summary>
    public const string Language = "text";

    /// <summary>What a line of text is read as: a line holding what is written on it as words.</summary>
    public static readonly LineShape Shape = new(TextKinds.Line, Kinds.Words);

    /// <summary>Text, read as written: its lines.</summary>
    public static ContentNode Parse(string? source)
    {
        var text = ContentDocument.Of(source ?? string.Empty);
        return new BlockNode(Language, LineStretches.Lines(text, 0, text.Length, Shape), TextKinds.Text, offset: 0);
    }

    /// <summary>A parse reading text a stretch at a time, as everything read line by line is, and again from the lines a change reached (<see cref="LineStretches"/>).</summary>
    public static Func<ContentStretch, ContentParse> Windowed() =>
        stretch => LineStretches.Read(stretch, Shape, lines => new BlockNode(Language, lines, TextKinds.Text, offset: 0));
}
