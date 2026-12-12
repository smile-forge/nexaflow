using System;
using System.IO;

namespace Nexaflow.IO.Common;

/// <summary>
/// A read-only, seekable view of part of another seekable stream: <paramref name="length"/> bytes from <paramref name="offset"/>, as if
/// they were the whole stream. For a format carried inside a file with something ahead of it — a zip behind a Chrome extension's
/// header — read where it starts without copying it out. Disposing the window disposes the stream it views unless
/// <paramref name="leaveOpen"/>.
/// </summary>
public sealed class StreamWindow(Stream inner, long offset, long length, bool leaveOpen = false) : Stream
{
    private long _position;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;

    public override long Position
    {
        get => _position;
        set => _position = value is >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var left = length - _position;
        if (left <= 0) return 0;
        if (buffer.Length > left) buffer = buffer[..(int)left];
        inner.Position = offset + _position;
        var read = inner.Read(buffer);
        _position += read;
        return read;
    }

    public override long Seek(long to, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => to,
        SeekOrigin.Current => _position + to,
        _ => length + to,
    };

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !leaveOpen) inner.Dispose();
        base.Dispose(disposing);
    }
}
