using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common;

namespace Nexaflow.IO.Documents.Writing;

/// <summary>
/// What a document of a format is packed in, where it is — one document and the files it names, zipped together. A package is worked on
/// unpacked in a folder of its own and packed again on every save; while it is edited, the package itself is what is held against other writers.
/// </summary>
public interface IWritingPackage
{
    /// <summary>Whether <paramref name="path"/> names a package rather than a document on its own.</summary>
    bool Names(string path);

    /// <summary>Lays the package at <paramref name="package"/> out in <paramref name="folder"/>, and gives its document's text.</summary>
    Task<string> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct);

    /// <summary>
    /// Writes <paramref name="text"/> — a document whose files are read from <paramref name="folder"/> — as the package
    /// <paramref name="package"/>, put in place whole; and the names it gives of files it could not find.
    /// </summary>
    Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, string text, string folder, string package, CancellationToken ct);
}

/// <summary>What carries the files a document shows or links to beside itself when it is saved in another folder, so it still shows them.</summary>
public interface IWritingAttachments
{
    /// <summary>
    /// Copies what <paramref name="text"/> names beside itself from <paramref name="from"/> to the same places under <paramref name="to"/>;
    /// and the names it gives of files that were not there.
    /// </summary>
    Task<IReadOnlyList<string>> CarryAsync(IVirtualFileSystem vfs, string text, string from, string to, CancellationToken ct);
}
