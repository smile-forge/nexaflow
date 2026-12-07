using System.Text;

namespace Nexaflow.Features.Hex.Models;

/// <summary>Bytes written out as text: the classic offset / hex / ASCII dump the assistant reads, and the plain hex pairs a copy places.</summary>
public static class ByteDump
{
    /// <summary>Sixteen bytes a line: an eight-digit offset, the bytes as hex split eight and eight, then the printable ones as ASCII.</summary>
    public static string Format(long baseOffset, ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < bytes.Length; i += 16)
        {
            sb.Append($"{baseOffset + i:X8}  ");
            int rowLen = Math.Min(16, bytes.Length - i);
            for (int j = 0; j < 16; j++)
            {
                sb.Append(j < rowLen ? $"{bytes[i + j]:X2} " : "   ");
                if (j == 7) sb.Append(' ');
            }
            sb.Append(' ');
            for (int j = 0; j < rowLen; j++)
            {
                byte b = bytes[i + j];
                sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The bytes as hex pairs with a space between — "DE AD BE EF", what find_bytes and overwrite_bytes take back.</summary>
    public static string Pairs(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return string.Empty;
        var sb = new StringBuilder(bytes.Length * 3 - 1);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(bytes[i].ToString("X2"));
        }
        return sb.ToString();
    }
}
