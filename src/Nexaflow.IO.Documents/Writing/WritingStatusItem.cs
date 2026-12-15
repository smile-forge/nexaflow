namespace Nexaflow.IO.Documents.Writing;

/// <summary>One item of a document's footer: what it says, already in the reader's language, and what it says on hover.</summary>
public sealed record WritingStatusItem(string Text, string? Tip = null);
