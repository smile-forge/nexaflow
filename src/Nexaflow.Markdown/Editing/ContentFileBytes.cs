using System;
using System.IO;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// Where a <see cref="ContentFile"/> reads its bytes: the file itself, through a handle on it, or a copy of it as it was read that no other
/// program can change. A copy holds the same bytes at the same offsets, so the blocks scanned from the file name them in it too, and whatever
/// reads the file — a block, a scan, a save writing what was not edited — reads it the same, whichever it is.
/// </summary>
internal abstract class ContentFileBytes : IDisposable
{
    /// <summary>How many bytes there are, the encoding's mark included.</summary>
    public abstract long Length { get; }

    /// <summary>Reads into <paramref name="into"/> from byte <paramref name="at"/>, and says how many it read: none from the end on.</summary>
    public abstract int Read(Span<byte> into, long at);

    /// <summary>Lets go of what the bytes are read from.</summary>
    public abstract void Dispose();
}

/// <summary>The file's own bytes, read through a handle on it: one shared with other writers, or one held against them (<see cref="FileHold"/>).</summary>
internal sealed class HandleBytes(SafeFileHandle handle) : ContentFileBytes
{
    public override long Length => RandomAccess.GetLength(handle);

    public override int Read(Span<byte> into, long at) => RandomAccess.Read(handle, into, at);

    public override void Dispose() => handle.Dispose();
}

/// <summary>The file's bytes as they were read, copied into memory, where no other program can change them.</summary>
internal sealed class CopiedBytes : ContentFileBytes
{
    private byte[] _bytes;

    private CopiedBytes(byte[] bytes) => _bytes = bytes;

    public override long Length => _bytes.Length;

    public override int Read(Span<byte> into, long at)
    {
        if (at >= _bytes.Length) return 0;

        var count = (int)Math.Min(into.Length, _bytes.Length - at);
        _bytes.AsSpan((int)at, count).CopyTo(into);
        return count;
    }

    /// <summary>Lets the copy go, though whatever still holds this cannot.</summary>
    public override void Dispose() => _bytes = [];

    /// <summary>
    /// Every byte of the file <paramref name="handle"/> is open on, copied — read while it is held against other writers, so the copy is the
    /// file as one moment had it.
    /// </summary>
    public static CopiedBytes Of(SafeFileHandle handle, CancellationToken cancel = default)
    {
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)RandomAccess.GetLength(handle)));

        for (var at = 0; at < bytes.Length;)
        {
            cancel.ThrowIfCancellationRequested();

            var read = RandomAccess.Read(handle, bytes.AsSpan(at, Math.Min(bytes.Length - at, ContentFile.BlockBytes * 16)), at);
            if (read <= 0) throw new IOException("the file grew shorter while it was held against other writers");
            at += read;
        }

        return new CopiedBytes(bytes);
    }
}
