using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Packaging;

namespace Nexaflow.Features.Markdown.Model;

/// <summary>
/// The file a Markdown tab is open on, as it is read and written: a Markdown file read where it lives, the files it shows or links to
/// beside it; or a Markdown Package (*.mdz), unpacked into a working folder of its own while it is open and packed again on every save.
/// What it knows is where the document is and where its attachments are read from (<see cref="Folder"/>); what the document says is the
/// page's, handed in to be written.
/// </summary>
/// <param name="vfs">The runtime's file system the document is read and written through — on disk, in an archive or on a location.</param>
/// <param name="path">The file the document is opened from.</param>
public sealed class MarkdownFile(IVirtualFileSystem vfs, string path)
{
    /// <summary>The file the document is: the one it was opened from, then the one it was last saved as.</summary>
    public string Path { get; private set; } = path;

    /// <summary>
    /// Where the files the document shows or links to are read from: the file's own folder — or, for a Markdown Package, the folder it is
    /// unpacked in while it is open, which a save packs up again. Null for a file named without a folder.
    /// </summary>
    public string? Folder { get; private set; } = System.IO.Path.GetDirectoryName(path) is { Length: > 0 } folder ? folder : null;

    /// <summary>The folder a Markdown Package was unpacked into to be worked on, let go of when the document is.</summary>
    private string? _unpacked;

    /// <summary>
    /// Reads the document, its line ends made <c>\n</c>: a Markdown Package unpacked into a folder of its own, its attachments beside its
    /// document there; anything else read where it is. Null where there is no such file, which is a new document. A file that cannot be
    /// read throws as the file system does.
    /// </summary>
    public async Task<string?> ReadAsync()
    {
        if (!await vfs.ExistsAsync(Path)) return null;
        if (!MarkdownPackage.Names(Path)) return (await vfs.ReadAllTextAsync(Path)).ReplaceLineEndings("\n");

        // A working copy, as a draft is kept: Windows' clean-up of the temp folder would take its attachments while it is open, and the
        // next save would pack it without them.
        var unpacked = _unpacked = DraftLocation.NewFolder();
        var text = (await MarkdownPackage.UnpackAsync(vfs, Path, unpacked)).ReplaceLineEndings("\n");
        Folder = unpacked;
        return text;
    }

    /// <summary>
    /// Writes <paramref name="markdown"/> to the file — packed with its attachments, for a Markdown Package. The links whose files were not
    /// where the document keeps them, and so are not in the package.
    /// </summary>
    public async Task<IReadOnlyList<string>> WriteAsync(string markdown)
    {
        if (MarkdownPackage.Names(Path)) return await MarkdownPackage.PackAsync(vfs, markdown, Folder!, Path);

        await vfs.WriteAllTextAsync(Path, markdown);
        return [];
    }

    /// <summary>
    /// Writes <paramref name="markdown"/> to <paramref name="target"/> and makes the document that file. As a Markdown Package the files it
    /// shows or links to go inside it; as a Markdown file they are copied to the same places beside the new file, so it still shows them,
    /// and are read from there from then on. The links whose files could not be found, so the reader is told rather than finding them gone.
    /// Nothing changes where the write throws.
    /// </summary>
    public async Task<IReadOnlyList<string>> WriteAsAsync(string markdown, string target)
    {
        IReadOnlyList<string> lost;
        if (MarkdownPackage.Names(target))
        {
            lost = await MarkdownPackage.PackAsync(vfs, markdown, Folder ?? FolderOf(target), target);
        }
        else
        {
            lost = await CarryAttachmentsAsync(markdown, FolderOf(target));
            await vfs.WriteAllTextAsync(target, markdown);
            Folder = FolderOf(target);
        }

        Path = target;
        return lost;
    }

    /// <summary>
    /// Copies what <paramref name="markdown"/> links to beside the document into <paramref name="to"/>, as it is saved there; the links whose
    /// files were not where it keeps them.
    /// </summary>
    private async Task<IReadOnlyList<string>> CarryAttachmentsAsync(string markdown, string to)
    {
        if (Folder is not { } from || string.Equals(Full(from), to, StringComparison.OrdinalIgnoreCase)) return [];

        var missing = new List<string>();
        foreach (var attachment in MarkdownAttachments.Paths(markdown))
        {
            var source = System.IO.Path.Combine(from, attachment);
            if (!await vfs.ExistsAsync(source))
            {
                missing.Add(attachment);
                continue;
            }

            var copy = System.IO.Path.Combine(to, attachment);
            await vfs.CreateDirectoryAsync(System.IO.Path.GetDirectoryName(copy)!);
            await vfs.CopyFileAsync(source, copy, replace: true);
        }

        return missing;
    }

    /// <summary>Lets go of the folder a Markdown Package was unpacked in, once the document is closed.</summary>
    [LocalDiskOnly("the folder a Markdown Package was unpacked into, a draft folder of the app's own")]
    public void Release()
    {
        if (_unpacked is not { } unpacked) return;

        _unpacked = null;
        try { Directory.Delete(unpacked, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A path made whole — one in a namespace of its own (<c>::id\…</c>, a location) left as it is, which
    /// <see cref="System.IO.Path.GetFullPath(string)"/> would mangle.</summary>
    private static string Full(string path) => path.StartsWith("::", StringComparison.Ordinal) ? path : System.IO.Path.GetFullPath(path);

    /// <summary>The folder <paramref name="path"/> is in, made whole as <see cref="Full"/> makes it.</summary>
    private static string FolderOf(string path) => System.IO.Path.GetDirectoryName(Full(path))!;
}
