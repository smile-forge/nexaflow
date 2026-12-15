using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.IO.Documents.Writing;

/// <summary>
/// What a document of a format is packed in, where it is — one document and the files it names, zipped together. A package is read as its
/// document and the files it names, wherever those are read from while it is open — inside the package itself, or a folder it was laid out
/// in — and written whole on every save; while it is edited, the package itself is what is held against other writers.
/// </summary>
public interface IWritingPackage
{
    /// <summary>Whether <paramref name="path"/> names a package rather than a document on its own.</summary>
    bool Names(string path);

    /// <summary>
    /// Reads the package at <paramref name="package"/>: its document, where the files it names are read from, and the parts of it read as text.
    /// <paramref name="folder"/> is a folder of the reader's own, for whatever has to be put on this disk for the package to be read.
    /// </summary>
    Task<WritingUnpacked> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct);

    /// <summary>
    /// Writes <paramref name="document"/> — whose files are read from <paramref name="folder"/>, and whose parts were read as
    /// <paramref name="read"/> — as the package <paramref name="package"/>, put in place whole; and the names it gives of files it could not find.
    /// </summary>
    Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder, string package,
                                          CancellationToken ct);
}

/// <summary>
/// A package as it was read: its <paramref name="Document"/>; the <paramref name="Folder"/> the files it names are read from — the package
/// itself, through the file system, or a folder it was laid out in; and the <paramref name="Parts"/> of it read as text, which a save writes
/// back as the bytes they were read from where nothing changed them.
/// </summary>
public sealed record WritingUnpacked(ContentDocument Document, string Folder, IReadOnlyList<PackageTextPart> Parts);

/// <summary>What carries the files a document shows or links to beside itself when it is saved in another folder, so it still shows them.</summary>
public interface IWritingAttachments
{
    /// <summary>
    /// Copies what <paramref name="text"/> names beside itself from <paramref name="from"/> to the same places under <paramref name="to"/>;
    /// and the names it gives of files that were not there.
    /// </summary>
    Task<IReadOnlyList<string>> CarryAsync(IVirtualFileSystem vfs, string text, string from, string to, CancellationToken ct);
}
