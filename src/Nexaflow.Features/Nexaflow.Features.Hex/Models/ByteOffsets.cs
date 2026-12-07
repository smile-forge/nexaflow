using System.Globalization;

namespace Nexaflow.Features.Hex.Models;

/// <summary>
/// The ways an offset reaches the hex view as text, each read the way its writer writes it. A page parameter — another feature's link
/// into the file — is decimal unless it says <c>0x</c>. An argument the assistant wrote is the same, then bare hex as a last resort, since
/// a model quoting a dump often drops the prefix. The Go To box asks for hex, so what is typed there is hex first and decimal only when it
/// cannot be.
/// </summary>
public static class ByteOffsets
{
    /// <summary>A page parameter: decimal, or <c>0x</c> hex. -1 when absent, negative or unreadable.</summary>
    public static long ParseParameter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1;

        text = text.Trim();
        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (hex) text = text[2..];

        return long.TryParse(text,
                             hex ? NumberStyles.HexNumber : NumberStyles.Integer,
                             CultureInfo.InvariantCulture, out long value) && value >= 0
            ? value
            : -1;
    }

    /// <summary>A tool argument: <c>0x</c> hex, otherwise decimal, otherwise bare hex.</summary>
    public static bool TryParseArgument(string? text, out long offset)
    {
        offset = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out offset);
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out offset)) return true;
        return long.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out offset);
    }

    /// <summary>What was typed in the Go To box: hex, with or without its <c>0x</c>, and decimal when it is not hex. Empty is offset 0.</summary>
    public static bool TryParseTyped(string? text, out long offset)
    {
        var typed = (text ?? string.Empty).Trim();
        var digits = typed.TrimStart('0', 'x', 'X');
        if (long.TryParse(string.IsNullOrEmpty(digits) ? "0" : digits,
                          NumberStyles.HexNumber, CultureInfo.InvariantCulture, out offset))
            return true;

        return long.TryParse(typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out offset);
    }
}
