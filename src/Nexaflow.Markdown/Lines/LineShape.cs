using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Lines;

/// <summary>
/// What a line of content read line by line is read as, in its language: what the line is called (<paramref name="Line"/>), and what the run of
/// what is written on it is (<paramref name="Written"/>) — code's lines hold it as written until a stage colours it, text's as words.
/// </summary>
public sealed record LineShape(string Line, string Written)
{
    /// <summary>
    /// The line of <paramref name="characters"/> from <paramref name="start"/> to <paramref name="end"/>, a line feed and the return before it its
    /// last where it ends with one: a piece naming no place of its own (<see cref="ContentNode.IsOrigin"/>), so it is the very line wherever a change
    /// moves it, holding what is written on it as one run standing for those characters where they are held, and its line end.
    /// </summary>
    public ContentNode Read(IContentCharacters characters, int start, int end)
    {
        var written = end;
        if (end > start && characters[end - 1] == '\n')
        {
            written = end - 1;
            if (written > start && characters[written - 1] == '\r') written--;
        }

        var held = new ContentNode[(written > start ? 1 : 0) + (end > written ? 1 : 0)];
        var at = 0;

        if (written > start) held[at++] = ContentNode.Leaf(this.Written, characters, start, written - start, offset: 0);
        if (end > written) held[at] = ContentNode.Leaf(LineKinds.LineEnd, end - written == 2 ? "\r\n" : "\n", Roles.Separator, offset: written - start);

        return ContentNode.OriginBranch(this.Line, new ContentList<ContentNode>(held));
    }
}
