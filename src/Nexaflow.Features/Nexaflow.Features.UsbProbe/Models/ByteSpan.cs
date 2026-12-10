namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>A run of bytes in a buffer: where it starts and how many.</summary>
public readonly record struct ByteSpan(int Offset, int Length)
{
    public int End => Offset + Length;
    public bool Contains(int offset) => offset >= Offset && offset < End;
}
