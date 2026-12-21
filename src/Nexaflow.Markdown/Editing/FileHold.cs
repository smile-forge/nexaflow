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
/// What a save takes for as long as it writes over a file (<see cref="ForSave"/>); what a <see cref="ContentFile"/> takes while it copies
/// the file at its first edit, and keeps where the file is too long to copy; and what anything else edited whole — a package unpacked to be
/// worked on, say — takes over the file it will be written back to.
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

        var opened = Opened(path, out var handle);
        if (handle is null) return opened;

        if (RandomAccess.GetLength(handle) != read.Length || File.GetLastWriteTimeUtc(path) != read.Written)
        {
            handle.Dispose();
            return ContentFileHold.Changed;
        }

        hold = new FileHold(handle);
        return ContentFileHold.Held;
    }

    /// <summary>
    /// Holds the file at <paramref name="path"/> for as long as a save puts another in its place: once it is still as it was read
    /// (<paramref name="read"/>), or whatever it now is where <paramref name="read"/> is null — the reader having agreed to write over what
    /// another program wrote, or nothing having been read from it. Null where no file is there, so there is nothing to hold. Throws
    /// <see cref="FileChangedSinceReadException"/> where it is not as it was read, or is gone, and <see cref="FileInUseException"/> where another
    /// program has it open to write.
    /// </summary>
    public static FileHold? ForSave(string path, FileAsRead? read)
    {
        if (read is { } asRead)
        {
            return Take(path, asRead, out var hold) switch
            {
                ContentFileHold.Held             => hold,
                ContentFileHold.WrittenElsewhere => throw new FileInUseException(path),
                _                                => throw new FileChangedSinceReadException(path),
            };
        }

        return Opened(path, out var handle) switch
        {
            ContentFileHold.WrittenElsewhere => throw new FileInUseException(path),
            _                                => handle is null ? null : new FileHold(handle),
        };
    }

    /// <summary>
    /// The file at <paramref name="path"/> opened to be read with writers denied: <see cref="ContentFileHold.Held"/> with its handle, or no handle
    /// and <see cref="ContentFileHold.Changed"/> where it is gone, <see cref="ContentFileHold.WrittenElsewhere"/> where another program has it
    /// open to write.
    /// </summary>
    private static ContentFileHold Opened(string path, out SafeFileHandle? handle)
    {
        handle = null;

        try
        {
            // Read access, denying writers — so no other program writes it, and this one only reads it: a save writes another file.
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return ContentFileHold.Held;
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            return ContentFileHold.Changed;
        }
        catch (IOException)
        {
            return ContentFileHold.WrittenElsewhere;
        }
    }

    /// <summary>Lets go of the file, so other programs may write it again.</summary>
    public void Dispose() => this.Handle.Dispose();
}

/// <summary>A save refused because another program changed the file since it was read, which the save would write over.</summary>
public sealed class FileChangedSinceReadException(string path) : IOException($"{System.IO.Path.GetFileName(path)} changed on disk since it was read.");

/// <summary>A save refused because another program has the file open to write.</summary>
public sealed class FileInUseException(string path) : IOException($"Another program is writing {System.IO.Path.GetFileName(path)}.");
