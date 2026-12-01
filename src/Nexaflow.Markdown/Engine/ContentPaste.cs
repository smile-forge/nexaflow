namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What a paste comes to, for the content to write at the caret: the words, which the language the caret is in reads as it will,
/// and the same as Markdown, written as it stands where that language says nothing of words.
/// </summary>
public sealed record ContentPaste(string Words, string Markdown);
