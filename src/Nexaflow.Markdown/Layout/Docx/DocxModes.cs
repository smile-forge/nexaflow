namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What of a Word document the reader writes in (<see cref="LayoutHost.Mode"/>), as Word's own two: its body, or its pages' headers and footers.
/// Whichever is not written in is drawn half as strong, out of the caret's reach, and two presses on it go into it.
/// </summary>
public static class DocxModes
{
    /// <summary>The body: what the reader writes in when a document opens.</summary>
    public const string Body = "body";

    /// <summary>The headers and footers of the document's pages.</summary>
    public const string HeaderFooter = "header-footer";
}
