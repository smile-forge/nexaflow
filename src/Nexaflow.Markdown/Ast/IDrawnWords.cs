namespace Nexaflow.Markdown.Ast;

/// <summary>
/// A node whose words are not the characters it holds but what it draws from them — a page of a PDF, whose strings are codes its
/// fonts turn into letters, set wherever the page says — told line by line in the order a reader reads them, every piece with the
/// stretch of source it was drawn from (<see cref="Engine.DrawnText"/>).
/// </summary>
public interface IDrawnWords
{
    /// <summary>
    /// Each line of words, in reading order: what each piece says, and the source it was drawn from — counted as the node's own parts count
    /// their offsets: from where it starts where it is an origin (<see cref="ContentNode.IsOrigin"/>), from the origin holding it otherwise.
    /// </summary>
    IEnumerable<IReadOnlyList<(string Says, SourcePlace From)>> Lines { get; }
}
