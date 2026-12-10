using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace Nexaflow.Markdown.Editing;

/// <summary>A file as it was when it was read: how long it was, and when it was last written — what it has to still be before an edit is written over what it said.</summary>
public readonly record struct FileAsRead(long Length, DateTime Written)
{
    /// <summary>The file at <paramref name="path"/> as it is now.</summary>
    public static FileAsRead Of(string path)
    {
        var info = new FileInfo(path);
        return new FileAsRead(info.Length, info.LastWriteTimeUtc);
    }
}

/// <summary>
/// A file held against other writers while an edit is written to it: open to be read, every other program denied the right to write it
/// until the hold is let go. A save writes another file beside it and puts that in its place, which the hold allows.
/// <para>
/// What a <see cref="ContentFile"/> takes on its first edit, and what anything else edited whole — a package unpacked to be worked on,
/// say — takes over the file it will be written back to.
/// </para>
/// </summary>
public sealed class FileHold : IDisposable
{
    private FileHold(SafeFileHandle handle) => this.Handle = handle;

    /// <summary>The file, open to be read, with writers denied.</summary>
    public SafeFileHandle Handle { get; }

    /// <summary>
    /// Holds the file at <paramref name="path"/> if it is still as it was read (<paramref name="read"/>). It is held first and compared after,
    /// so nothing can be written between the two. <see cref="ContentFileHold.Changed"/>, and let go again, where it is not as it was read or
    /// is gone; <see cref="ContentFileHold.WrittenElsewhere"/> where another program has it open to write.
    /// </summary>
    public static ContentFileHold Take(string path, FileAsRead read, out FileHold? hold)
    {
        hold = null;
        SafeFileHandle handle;

        try
        {
            // Read access, denying writers — so no other program writes it, and this one only reads it: a save writes another file.
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            return ContentFileHold.Changed;
        }
        catch (IOException)
        {
            return ContentFileHold.WrittenElsewhere;
        }

        if (RandomAccess.GetLength(handle) != read.Length || File.GetLastWriteTimeUtc(path) != read.Written)
        {
            handle.Dispose();
            return ContentFileHold.Changed;
        }

        hold = new FileHold(handle);
        return ContentFileHold.Held;
    }

    /// <summary>Lets go of the file, so other programs may write it again.</summary>
    public void Dispose() => this.Handle.Dispose();
}
