namespace Nexaflow.Features.Email.Reading;

/// <summary>What a part's MIME content type says of it: the extension to name it by when it arrived without a filename — backed by
/// MimeKit's table so both format readers synthesise the same one — whether its bytes read as text, and whether it is a message itself.</summary>
internal static class EmailMimeTypes
{
    public static string Extension(string? mimeType)
        => !string.IsNullOrWhiteSpace(mimeType) && MimeKit.MimeTypes.TryGetExtension(mimeType, out var ext)
            ? ext
            : ".bin";

    /// <summary>True for a content type whose bytes are readable as text: <c>text/*</c>, structured <c>+xml</c>/<c>+json</c> types, a short
    /// list of known textual application types, and embedded messages (<c>message/rfc822</c>).</summary>
    public static bool IsText(string? contentType)
    {
        var type = Bare(contentType);
        if (type.Length == 0) return false;
        if (type.StartsWith("text/", StringComparison.Ordinal)) return true;
        if (type.EndsWith("+xml", StringComparison.Ordinal) || type.EndsWith("+json", StringComparison.Ordinal)) return true;
        return type is "application/json" or "application/xml" or "application/xhtml+xml"
                    or "application/javascript" or "application/ecmascript"
                    or "application/x-yaml" or "application/yaml" or "application/x-sh"
                    or "message/rfc822";
    }

    /// <summary>True for a message carried inside another: <c>message/rfc822</c>.</summary>
    public static bool IsMessage(string? contentType) => Bare(contentType) == "message/rfc822";

    /// <summary>The type without its parameters, in lower case; empty where there is none.</summary>
    private static string Bare(string? contentType) =>
        string.IsNullOrWhiteSpace(contentType) ? string.Empty : contentType.Split(';')[0].Trim().ToLowerInvariant();
}
