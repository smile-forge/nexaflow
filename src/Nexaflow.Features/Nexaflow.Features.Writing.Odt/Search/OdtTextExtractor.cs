using System.IO;
using System.Text;
using Nexaflow.Features.Common.Search;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Odt;

namespace Nexaflow.Features.Writing.Odt.Search;

/// <summary>
/// Makes OpenDocument texts searchable by content. Without this an <c>.odt</c> is a zip to the search verifier, whose words are compressed
/// and never found, and a flat <c>.fodt</c> is XML whose every tag and style name would be a match.
/// <para>
/// The words are the ones the page draws: the document's text read and worked over as the <c>odt</c> language reads it, a paragraph to a
/// line. Stateless, as the contract requires — every piece of working state lives in the call.
/// </para>
/// </summary>
public sealed class OdtTextExtractor(IVirtualFileSystem vfs) : IFileTextExtractor
{
    // Asked for every candidate file in a sweep, so it stays an extension test and never opens anything.
    public bool CanExtract(string path) =>
        !string.IsNullOrEmpty(path) && (OdtPackage.Names(path) || string.Equals(Path.GetExtension(path), OdtWritingFormat.FlatExtension, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The document's words, or null when it could not be read or is not an OpenDocument after all — null sends the verifier to its own
    /// reading. A file longer than <paramref name="maxBytes"/> is not read: a package cannot be read in part, and a flat document's words are
    /// only known from the whole of it.
    /// </summary>
    public Task<string?> ExtractAsync(string path, long maxBytes, CancellationToken ct) =>
        Task.Run(() => ExtractCoreAsync(path, maxBytes, ct), ct);

    private async Task<string?> ExtractCoreAsync(string path, long maxBytes, CancellationToken ct)
    {
        if (maxBytes <= 0) return null;

        try
        {
            var bytes = await vfs.ReadAllBytesAsync(path, ct);
            if (bytes.LongLength > maxBytes) return null;

            var source = OdtPackage.Names(path) ? OdtPackage.Read(bytes) : Encoding.UTF8.GetString(bytes);
            return source is not null && OdtWritingFormat.Opens(ContentDocument.Of(source)) ? OdtParser.Text(source) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Locked, gone, unreadable or no package: "couldn't tell", never a crash.
            return null;
        }
    }
}
