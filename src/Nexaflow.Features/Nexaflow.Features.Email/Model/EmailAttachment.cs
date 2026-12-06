using System.IO;
using System.Linq;
using System.Text;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Email.Reading;

namespace Nexaflow.Features.Email.Model;

/// <summary>
/// One decoded email part exposed as a file. <see cref="EntryName"/> is the stable, collision-free,
/// forward-slash VFS entry name (what <c>HandleObject(emlPath + EntryName)</c> resolves to and what
/// <see cref="Nexaflow.IO.Common.VirtualEntry.Name"/> carries); <see cref="DisplayName"/> is the original
/// filename for the UI. The <b>same</b> instance backs both the VFS session's entry list and the view-model's
/// attachment strip, so index <i>n</i> means the same part on both sides.
/// </summary>
internal sealed class EmailAttachment
{
    public required string EntryName { get; init; }
    public required string DisplayName { get; init; }
    public required string ContentType { get; init; }

    /// <summary>Decoded bytes. Held in memory because the parsed <see cref="EmailDocument"/> is cached and
    /// (for <c>.eml</c>) MimeKit already buffers part content on a non-persistent load.</summary>
    public required byte[] Content { get; init; }

    public long Size => Content.LongLength;

    /// <summary>True for a part rendered inside the body (a <c>cid:</c> image or a <c>Content-Disposition:
    /// inline</c> part) rather than a user-facing attachment. Inline parts are still entries.</summary>
    public bool IsInline { get; init; }

    /// <summary>The MIME Content-ID (angle brackets stripped), for matching <c>cid:</c> references in the
    /// HTML body. Null when the part has none.</summary>
    public string? ContentId { get; init; }

    /// <summary>Whether its bytes read as text (<see cref="EmailMimeTypes.IsText"/>) — what the assistant may be handed, and a search looks inside.</summary>
    public bool IsText => EmailMimeTypes.IsText(ContentType);

    /// <summary>Whether it is a message of its own carried in this one: a forward.</summary>
    public bool IsMessage => EmailMimeTypes.IsMessage(ContentType);

    /// <summary>Its bytes read as UTF-8 text.</summary>
    public string Text => Encoding.UTF8.GetString(Content);

    /// <summary>The message it carries, read; null where it carries none or what it carries cannot be read as one.</summary>
    public EmailDocument? CarriedMessage()
    {
        if (!IsMessage) return null;

        try
        {
            using var bytes = new MemoryStream(Content, writable: false);
            return EmailDocumentReader.Instance.Read(bytes, DisplayName);
        }
        catch (Exception)
        {
            // A forward too broken to read is still an attachment — one a search finds nothing inside.
            return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="matcher"/> finds this part: by its name, inside its text, or — for a message it carries — in that message's
    /// headers, its body and, <paramref name="depth"/> messages deep at most, anything it carries in turn; so "find invoice" reaches an
    /// invoice attached to a forwarded mail without a message nested in itself going on for ever.
    /// </summary>
    public bool Mentions(TextSearchMatcher matcher, int depth)
    {
        if (matcher.Matches(DisplayName)) return true;
        if (IsText && matcher.ScanLines(Text).Any()) return true;
        if (depth <= 0 || CarriedMessage() is not { } carried) return false;

        if (carried.Headers.Any(header => matcher.Matches($"{header.Field}: {header.Value}"))) return true;

        var body = !string.IsNullOrEmpty(carried.TextBody) ? carried.TextBody : carried.HtmlBody;
        if (!string.IsNullOrEmpty(body) && matcher.ScanLines(body).Any()) return true;

        return carried.Attachments.Any(part => part.Mentions(matcher, depth - 1));
    }
}
