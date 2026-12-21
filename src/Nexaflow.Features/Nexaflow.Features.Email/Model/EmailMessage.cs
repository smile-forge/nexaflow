using System.IO;
using System.Linq;
using System.Text;
using Nexaflow.Features.Email.Reading;
using Nexaflow.Features.Email.Services;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Documents;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;

namespace Nexaflow.Features.Email.Model;

/// <summary>
/// A message as its page shows it, read once from where it is kept and decided once: which form it was sent in the rendered body is
/// drawn from — its HTML made markdown, the RTF Outlook kept it as, or its plain text — the words each form reads as, the pictures the
/// rendered body shows, and which of its parts are attachments rather than part of the body. Holds the folder its inline pictures and
/// its browser copy are written to, let go of on <see cref="Dispose"/>.
/// </summary>
internal sealed class EmailMessage : IDisposable
{
    /// <summary>Largest attachment the assistant is handed whole.</summary>
    public const long MaxReadableAttachmentBytes = 256 * 1024;

    private readonly HtmlBodyExporter _exporter;

    private EmailMessage(EmailDocument document, string fileName, IVirtualFileSystem files)
    {
        Document = document;
        FileName = fileName;
        _exporter = new HtmlBodyExporter(document);

        // A rich-text message that kept no plain text of its own reads as the words its RTF draws.
        PlainText = document.TextBody ?? (document.RtfBody is { } words ? RtfParser.Text(words) : string.Empty);
        HtmlSource = document.HtmlBody ?? string.Empty;

        if (!string.IsNullOrEmpty(document.HtmlBody))
        {
            RenderedText = HtmlToMarkdown.Convert(_exporter.RewriteCidToLocal(document.HtmlBody));
            RenderedWords = RenderedText;
            Pictures = new DocumentPictures(files, _exporter.InlineBaseDirectory);
        }
        else if (!string.IsNullOrEmpty(document.RtfBody))
        {
            // Drawn as the RTF it is, by the same surface — not turned into anything else first — and read as the words it draws.
            RenderedLanguage = RtfParser.Language;
            RenderedText = document.RtfBody;
            RenderedWords = RtfParser.Text(document.RtfBody);
        }
        else
        {
            // Plain text reads acceptably as markdown text, so it keeps the same rendered pane.
            RenderedText = document.TextBody ?? string.Empty;
            RenderedWords = RenderedText;
        }

        Attachments = [.. document.Attachments.Where(part => !part.IsInline)];
        InlineImageCount = document.Attachments.Count - Attachments.Count;
    }

    /// <summary>
    /// Reads the message at <paramref name="path"/> through <paramref name="files"/> — on disk, in an archive or on a location, where reading
    /// it is a round trip — and decides how it is shown.
    /// </summary>
    public static async Task<EmailMessage> ReadAsync(IVirtualFileSystem files, string path)
    {
        await using var stream = await files.OpenReadAsync(path, ReadIntent.Whole);
        var fileName = Path.GetFileName(path);
        return new EmailMessage(EmailDocumentReader.Instance.Read(stream, fileName), fileName, files);
    }

    /// <summary>The message as it was read: its envelope, its headers, its body in each form and every part.</summary>
    public EmailDocument Document { get; }

    /// <summary>The name of the file it was read from.</summary>
    public string FileName { get; }

    /// <summary>When it was sent, in the reader's own time and words; null where it does not say.</summary>
    public string? DateText => Document.Date?.LocalDateTime.ToString("f");

    /// <summary>Its plain text: the text part as written, or the words its RTF draws; empty where it has neither.</summary>
    public string PlainText { get; }

    /// <summary>Its HTML as written; empty where it has none.</summary>
    public string HtmlSource { get; }

    /// <summary>Whether it was sent as HTML — what its source view and the browser copy show.</summary>
    public bool HasHtmlBody => HtmlSource.Length > 0;

    /// <summary>What the rendered body is drawn from, written in <see cref="RenderedLanguage"/>.</summary>
    public string RenderedText { get; }

    /// <summary>The name of the language <see cref="RenderedText"/> is written in: markdown, or RTF for a message kept as rich text.</summary>
    public string RenderedLanguage { get; } = ContentLanguages.MarkdownLanguage;

    /// <summary>The words the rendered body reads as — what a search of it looks in. A rich-text body's words, never the RTF they are drawn from.</summary>
    public string RenderedWords { get; }

    /// <summary>The pictures the rendered body shows: its inline parts, written out beside it, read through the file system. Null where it is not HTML.</summary>
    public IContentPictures? Pictures { get; }

    /// <summary>The parts a reader opens on their own, in the order the message carries them — not the pictures inside the body.</summary>
    public IReadOnlyList<EmailAttachment> Attachments { get; }

    /// <summary>How many of its parts are pictures inside the body.</summary>
    public int InlineImageCount { get; }

    /// <summary>The body as a reader is given it to read: the words it was written in, its plain text where it has some.</summary>
    public string ReadableBody => PlainText.Length > 0 ? PlainText : RenderedText;

    /// <summary>What names it: its subject, or the file's name where it has none.</summary>
    public string Title => Document.Subject ?? FileName;

    /// <summary>The whole message as text — every header, a blank line, then the whole body.</summary>
    public string FullText()
    {
        var text = new StringBuilder();
        foreach (var header in Document.Headers) text.AppendLine($"{header.Field}: {header.Value}");
        text.AppendLine();
        text.Append(ReadableBody.Length > 0 ? ReadableBody : "(this message has no text body)");
        return text.ToString();
    }

    /// <summary>Each attachment's name, type and size, a line each, and how many pictures are inside the body.</summary>
    public string AttachmentListing()
    {
        var listing = new StringBuilder();
        foreach (var attachment in Attachments)
            listing.AppendLine($"- {attachment.DisplayName} ({attachment.ContentType}, {SizeFormatter.FormatBytes(attachment.Size)})");
        if (InlineImageCount > 0)
            listing.AppendLine($"({InlineImageCount} inline image(s) embedded in the body.)");
        return listing.ToString();
    }

    /// <summary>The attachment called <paramref name="name"/>, by the name it was sent with or the one it is reached by; null where none is.</summary>
    public EmailAttachment? Attachment(string name) => Attachments.FirstOrDefault(attachment =>
        string.Equals(attachment.DisplayName, name, StringComparison.OrdinalIgnoreCase)
     || string.Equals(attachment.EntryName, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Writes the body out — its HTML with its inline pictures beside it, or its plain text — for a browser to show as the sender laid it
    /// out, and returns where the page is.
    /// </summary>
    public string ExportForBrowser() => _exporter.ExportBrowserHtml();

    public void Dispose() => _exporter.Dispose();
}
