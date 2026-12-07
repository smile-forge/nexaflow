using System.Globalization;
using Nexaflow.Features.Hex.Buffer;

namespace Nexaflow.Features.Hex.Models;

/// <summary>
/// A run of bytes to look for — written as hex byte pairs ("DE AD BE EF") or as literal text — and the scan that finds it in a buffer.
/// </summary>
public static class BytePattern
{
    /// <summary>How far one search reads. A scan of a huge file is cut here so a search never holds up whoever asked; the result says
    /// whether it reached the end.</summary>
    public const long MaxScanBytes = 64L * 1024 * 1024;

    /// <summary>
    /// The bytes <paramref name="pattern"/> stands for: hex pairs when <paramref name="type"/> says "hex" (or, with no type, when the
    /// pattern looks like hex), otherwise the text's UTF-8 bytes. Null when hex was asked for and the digits do not make whole bytes.
    /// </summary>
    public static byte[]? Parse(string pattern, string? type)
    {
        bool hex = type is not null
            ? type.StartsWith("hex", StringComparison.OrdinalIgnoreCase)
            : LooksLikeHex(pattern);
        if (!hex) return System.Text.Encoding.UTF8.GetBytes(pattern);

        var cleaned = new string(pattern.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (cleaned.Length == 0 || cleaned.Length % 2 != 0) return null;
        var bytes = new byte[cleaned.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            if (!byte.TryParse(cleaned.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                return null;
        return bytes;
    }

    /// <summary>Whether <paramref name="text"/> is nothing but whole hex byte pairs, spaced or not.</summary>
    public static bool LooksLikeHex(string text)
    {
        var stripped = text.Where(c => !char.IsWhiteSpace(c)).ToArray();
        return stripped.Length > 0 && stripped.Length % 2 == 0 && stripped.All(Uri.IsHexDigit);
    }

    /// <summary>
    /// Offsets where <paramref name="needle"/> occurs in <paramref name="buffer"/> from <paramref name="start"/>, without overlap, at most
    /// <paramref name="max"/> of them and within <see cref="MaxScanBytes"/>; and whether the scan reached the end of the bytes.
    /// </summary>
    public static (List<long> Hits, bool ScannedToEnd) FindIn(HexBuffer buffer, byte[] needle, long start, int max)
    {
        var hits = new List<long>();
        long length = buffer.VirtualLength;
        if (needle.Length == 0 || needle.Length > length || start >= length) return (hits, true);

        long scanEnd   = Math.Min(length, start + MaxScanBytes);
        long lastStart = scanEnd - needle.Length;
        for (long i = start; i <= lastStart; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
                if (buffer.ReadByte(i + j) != needle[j]) { match = false; break; }
            if (!match) continue;

            hits.Add(i);
            if (hits.Count >= max) return (hits, false);
            i += needle.Length - 1;
        }
        return (hits, scanEnd >= length);
    }
}
