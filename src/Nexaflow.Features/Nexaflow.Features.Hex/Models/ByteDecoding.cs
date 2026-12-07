using System.Text;

namespace Nexaflow.Features.Hex.Models;

/// <summary>
/// Bytes read as characters, the way the decoded pane shows them: one character cell per byte, so the pane lines up with the hex beside
/// it. A byte that is not printable in the encoding shows as <see cref="Unprintable"/>; the cells after the first byte of a character
/// that takes several hold <see cref="Continuation"/>, drawn as blank and left out of a copy.
/// </summary>
public static class ByteDecoding
{
    /// <summary>What a byte that cannot be shown is drawn as.</summary>
    public const char Unprintable = '·';

    /// <summary>The cell of a byte that belongs to the character before it.</summary>
    public const char Continuation = '\0';

    /// <summary>
    /// What <see cref="HexEncoding.Auto"/> reads a file as, from its first bytes: a byte-order mark names UTF-8, UTF-16 LE or BE, and
    /// anything else is ASCII. <paramref name="head"/> is the first few bytes of a file <paramref name="length"/> long.
    /// </summary>
    public static HexEncoding Sniff(ReadOnlySpan<byte> head, long length)
    {
        if (length < 2 || head.Length < 2) return HexEncoding.Ascii;
        if (length >= 3 && head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return HexEncoding.Utf8;
        if (head[0] == 0xFF && head[1] == 0xFE) return HexEncoding.Utf16LE;
        if (head[0] == 0xFE && head[1] == 0xFF) return HexEncoding.Utf16BE;
        return HexEncoding.Ascii;
    }

    /// <summary>One cell per byte of <paramref name="bytes"/>, read as <paramref name="encoding"/> (Auto reads as ASCII: resolve it first).</summary>
    public static char[] Cells(ReadOnlySpan<byte> bytes, HexEncoding encoding) => encoding switch
    {
        HexEncoding.Utf8    => Utf8Cells(bytes),
        HexEncoding.Utf16LE => Utf16Cells(bytes, bigEndian: false),
        HexEncoding.Utf16BE => Utf16Cells(bytes, bigEndian: true),
        _                   => AsciiCells(bytes),
    };

    /// <summary>What the pane shows for <paramref name="bytes"/>, as one string — the characters without the blank cells that pad a
    /// several-byte character to its width.</summary>
    public static string Text(ReadOnlySpan<byte> bytes, HexEncoding encoding)
    {
        var cells = Cells(bytes, encoding);
        var sb = new StringBuilder(cells.Length);
        foreach (var c in cells)
            if (c != Continuation) sb.Append(c);
        return sb.ToString();
    }

    private static char[] AsciiCells(ReadOnlySpan<byte> bytes)
    {
        var cells = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
            cells[i] = bytes[i] is >= 0x20 and < 0x7F ? (char)bytes[i] : Unprintable;
        return cells;
    }

    private static char[] Utf8Cells(ReadOnlySpan<byte> bytes)
    {
        var cells = new char[bytes.Length];
        int i = 0;
        while (i < bytes.Length)
        {
            byte b = bytes[i];
            if (b < 0x80) { cells[i] = b >= 0x20 && b != 0x7F ? (char)b : Unprintable; i++; continue; }

            int length = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 0;
            if (length == 0 || i + length > bytes.Length || !Continues(bytes.Slice(i + 1, length - 1)))
            {
                cells[i] = Unprintable; i++; continue;
            }

            // One cell holds one UTF-16 unit: a character past the basic plane (a surrogate pair) shows as unprintable rather than half.
            var decoded = Encoding.UTF8.GetString(bytes.Slice(i, length));
            cells[i] = decoded.Length == 1 && !char.IsControl(decoded[0]) && decoded[0] != '�' ? decoded[0] : Unprintable;
            for (int k = 1; k < length; k++) cells[i + k] = Continuation;
            i += length;
        }
        return cells;
    }

    private static bool Continues(ReadOnlySpan<byte> tail)
    {
        foreach (var b in tail)
            if ((b & 0xC0) != 0x80) return false;
        return true;
    }

    private static char[] Utf16Cells(ReadOnlySpan<byte> bytes, bool bigEndian)
    {
        var cells = new char[bytes.Length];
        int i = 0;
        for (; i + 1 < bytes.Length; i += 2)
        {
            ushort unit = bigEndian
                ? (ushort)((bytes[i] << 8) | bytes[i + 1])
                : (ushort)((bytes[i + 1] << 8) | bytes[i]);
            char c = (char)unit;
            cells[i]     = unit >= 0x20 && unit < 0xFFFE && !char.IsControl(c) && !char.IsSurrogate(c) ? c : Unprintable;
            cells[i + 1] = Continuation;
        }
        if (i < bytes.Length) cells[i] = Unprintable;
        return cells;
    }
}
