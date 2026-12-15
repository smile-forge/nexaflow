using System.IO;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Packaging;

namespace Nexaflow.Features.Writing.Markdown;

/// <summary>
/// A Markdown Package (*.mdz) as the Writing page works on one: unpacked into a folder of its own while open — where what the document
/// names is read and written beside it — and packed again from that folder on each save.
/// </summary>
internal sealed class MarkdownWritingPackage : IWritingPackage
{
    public static MarkdownWritingPackage Instance { get; } = new();

    private MarkdownWritingPackage() { }

    public bool Names(string path) => MarkdownPackage.Names(path);

    public async Task<WritingUnpacked> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct) =>
        new(ContentDocument.Of(await MarkdownPackage.UnpackAsync(vfs, package, folder, ct)), folder, []);

    public Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder,
                                                 string package, CancellationToken ct) =>
        MarkdownPackage.PackAsync(vfs, document.ToString(), folder, package, ct);
}

/// <summary>
/// The files a Markdown document shows or links to beside itself, carried to the same places beside the file it is saved as, so it still
/// shows them there.
/// </summary>
internal sealed class MarkdownWritingAttachments : IWritingAttachments
{
    public static MarkdownWritingAttachments Instance { get; } = new();

    private MarkdownWritingAttachments() { }

    public async Task<IReadOnlyList<string>> CarryAsync(IVirtualFileSystem vfs, string text, string from, string to, CancellationToken ct)
    {
        if (string.Equals(Full(from), Full(to), StringComparison.OrdinalIgnoreCase)) return [];

        var missing = new List<string>();
        foreach (var attachment in MarkdownAttachments.Paths(text))
        {
            var source = Path.Combine(from, attachment);
            if (!await vfs.ExistsAsync(source, ct))
            {
                missing.Add(attachment);
                continue;
            }

            var copy = Path.Combine(to, attachment);
            await vfs.CreateDirectoryAsync(Path.GetDirectoryName(copy)!, ct);
            await vfs.CopyFileAsync(source, copy, replace: true, ct);
        }

        return missing;
    }

    /// <summary>A path made whole — one in a namespace of its own (<c>::id\…</c>, a location) left as it is, which
    /// <see cref="Path.GetFullPath(string)"/> would mangle.</summary>
    private static string Full(string path) => path.StartsWith("::", StringComparison.Ordinal) ? path : Path.GetFullPath(path);
}
