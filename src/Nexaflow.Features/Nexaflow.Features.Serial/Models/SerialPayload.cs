using System.Text;
using Nexaflow.Localization;

namespace Nexaflow.Features.Serial.Models;

/// <summary>What goes after a line that is sent as text.</summary>
public enum SerialLineEnding { None, CR, LF, CRLF }

/// <summary>What is typed to send, made into the bytes that go down the line: text with its line ending, or hex.</summary>
public static class SerialPayload
{
    /// <summary>Text with its line ending as UTF-8, or hex as the bytes it names; false, with what to tell the user, when there is nothing to send.</summary>
    public static bool TryEncode(string text, bool hex, SerialLineEnding ending, out byte[] bytes, out string? error)
    {
        error = null;
        if (hex)
        {
            var digits = string.Concat(text.Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? t[2..] : t)
                .Select(t => t.Length % 2 == 1 ? "0" + t : t));
            if (digits.Length == 0 || !digits.All(Uri.IsHexDigit)) { bytes = []; error = Str.Get("Serial.Status.NotHex"); return false; }
            bytes = Convert.FromHexString(digits);
            return true;
        }
        string suffix = ending switch { SerialLineEnding.CR => "\r", SerialLineEnding.LF => "\n", SerialLineEnding.CRLF => "\r\n", _ => "" };
        bytes = Encoding.UTF8.GetBytes(text + suffix);
        if (bytes.Length == 0) { error = Str.Get("Serial.Status.NothingToSend"); return false; }
        return true;
    }
}
