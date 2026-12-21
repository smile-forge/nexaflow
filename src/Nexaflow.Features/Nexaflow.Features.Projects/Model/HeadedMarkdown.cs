using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A markdown file with a heading of <c>key: value</c> lines between two <c>---</c> lines, the form a project's items are kept
/// in: a person and an assistant both read and write it as text. A line whose key is not asked for is kept as it was written,
/// so a file saved here loses nothing another version, or a person, put in it.
/// </summary>
public sealed class HeadedMarkdown
{
    private const string Fence = "---";

    private static readonly JsonSerializerOptions _quoted = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly List<string> _heading = [];

    /// <summary>Everything under the heading, exactly as written.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Reads <paramref name="text"/>.</summary>
    /// <exception cref="InvalidDataException">It has no heading, or the heading is never closed.</exception>
    public static HeadedMarkdown Parse(string text)
    {
        var file = new HeadedMarkdown();
        var at   = 0;
        if (TakeLine(text, ref at) != Fence) throw new InvalidDataException("it does not start with a '---' line.");

        while (TakeLine(text, ref at) is { } line)
        {
            if (line == Fence)
            {
                file.Body = text[at..];
                return file;
            }
            file._heading.Add(line);
        }
        throw new InvalidDataException("its heading is not closed by a '---' line.");
    }

    /// <summary>The heading's value under <paramref name="key"/>: null when there is none, or it is empty. Setting null takes
    /// the line out.</summary>
    public string? this[string key]
    {
        get
        {
            var line = LineOf(key);
            return line < 0 ? null : Read(key, _heading[line][(_heading[line].IndexOf(':') + 1)..].Trim());
        }
        set
        {
            var line = LineOf(key);
            if (value is null)
            {
                if (line >= 0) _heading.RemoveAt(line);
            }
            else if (line >= 0) _heading[line] = $"{key}: {Written(value)}";
            else _heading.Add($"{key}: {Written(value)}");
        }
    }

    public override string ToString() => string.Concat(
        Fence, "\n", string.Concat(_heading.Select(line => line + "\n")), Fence, "\n", Body);

    /// <summary>The line starting at <paramref name="at"/>, without its ending, and <paramref name="at"/> moved past it; null at the end.</summary>
    private static string? TakeLine(string text, ref int at)
    {
        if (at >= text.Length) return null;
        var end  = text.IndexOf('\n', at);
        var line = end < 0 ? text[at..] : text[at..end];
        at = end < 0 ? text.Length : end + 1;
        return line.TrimEnd();
    }

    private int LineOf(string key) => _heading.FindIndex(line =>
        line.IndexOf(':') is > 0 and var colon && line.AsSpan(0, colon).TrimEnd().Equals(key, StringComparison.OrdinalIgnoreCase));

    private static string? Read(string key, string written)
    {
        if (written.Length == 0) return null;
        if (written is ['\'', .., '\'']) return written[1..^1].Replace("''", "'");
        if (written[0] != '"') return written;

        try { return JsonSerializer.Deserialize<string>(written); }
        catch (JsonException) { throw new InvalidDataException($"its '{key}' has an opening quote and no closing one."); }
    }

    /// <summary>The value as it goes in the file: plain where it reads back the same, and as YAML would read it; quoted otherwise.</summary>
    private static string Written(string value)
    {
        var plain = value.Length > 0
                 && value == value.Trim()
                 && !value.Any(char.IsControl)
                 && !"\"'#&*!|>%@`[]{},?:-".Contains(value[0])
                 && !value.Contains(": ", StringComparison.Ordinal)
                 && !value.Contains(" #", StringComparison.Ordinal)
                 && !value.EndsWith(':');
        return plain ? value : JsonSerializer.Serialize(value, _quoted);
    }
}
