namespace Nexaflow.Features.Pdf.Reading;

/// <summary>
/// The one way into an open document: <paramref name="read"/> runs with the document's scope, off the UI thread and
/// under the lock that guards it, and returns default when the document cannot be opened.
/// </summary>
internal interface IPdfDocumentAccess
{
    Task<T?> ReadAsync<T>(Func<PdfDocumentScope, T> read, CancellationToken ct);
}
