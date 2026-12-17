using System.Buffers.Binary;

namespace Nexaflow.Fonts;

/// <summary>
/// Big-endian reads, as every sfnt field is stored. The plain reads throw past the end of what they are given; the <c>OrZero</c> reads
/// answer nought there, for a table read field by field where what is missing means nothing more.
/// </summary>
public static class SfntBytes
{
    public static int U16(ReadOnlySpan<byte> b, int at) => (b[at] << 8) | b[at + 1];

    public static short I16(ReadOnlySpan<byte> b, int at) => (short)U16(b, at);

    public static uint U32(ReadOnlySpan<byte> b, int at) =>
        ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3];

    public static int I32(ReadOnlySpan<byte> b, int at) => (int)U32(b, at);

    public static ushort U16OrZero(ReadOnlySpan<byte> span, int at) =>
        at >= 0 && at + 2 <= span.Length ? BinaryPrimitives.ReadUInt16BigEndian(span[at..]) : (ushort)0;

    public static short I16OrZero(ReadOnlySpan<byte> span, int at) =>
        at >= 0 && at + 2 <= span.Length ? BinaryPrimitives.ReadInt16BigEndian(span[at..]) : (short)0;

    public static uint U32OrZero(ReadOnlySpan<byte> span, int at) =>
        at >= 0 && at + 4 <= span.Length ? BinaryPrimitives.ReadUInt32BigEndian(span[at..]) : 0u;
}
