namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>Why the pages of one PDF are not inserted into another (<see cref="PdfPageEdits.Inserted"/>).</summary>
public enum PdfInsertRefusal
{
    /// <summary>A document has an XFA form, which lays out the whole document itself and cannot follow its pages.</summary>
    XfaForm,
}

/// <summary>The pages of one PDF are not inserted into another, for <see cref="Reason"/>.</summary>
public sealed class PdfInsertRefusedException(PdfInsertRefusal reason, int? document, string message) : ArgumentException(message)
{
    /// <summary>Why the pages are not inserted.</summary>
    public PdfInsertRefusal Reason { get; } = reason;

    /// <summary>Which of the documents inserted refuses, counted from nought; null for the document they were to be inserted into.</summary>
    public int? Document { get; } = document;
}
