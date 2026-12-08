using System.Collections.ObjectModel;
using System.Text;

namespace Nexaflow.Features.Serial.Models;

/// <summary>
/// What came and went on a port, a line at a time: bytes as they arrived gathered into lines, what was sent, and the
/// page's own notes. A received line stays open until a newline ends it, it reaches <see cref="LongestLine"/> bytes, or
/// the port has been <see cref="Quiet"/> for a moment; the oldest lines go once there are <see cref="MostLines"/>.
/// </summary>
public sealed class SerialTranscript
{
    public const int MostLines = 10_000, LongestLine = 512;
    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(250);

    /// <summary>The lines, oldest first — what the page lists.</summary>
    public ObservableCollection<SerialLine> Lines { get; } = [];

    /// <summary>Takes in a block the port delivered at <paramref name="at"/>, extending the open line or starting new ones.</summary>
    public void Receive(DateTimeOffset at, ReadOnlySpan<byte> bytes)
    {
        var rest = bytes;
        while (rest.Length > 0)
        {
            var open = Lines.Count > 0 ? Lines[^1] : null;
            bool extend = open is { Direction: SerialDirection.Received, EndsLine: false } && open.Length < LongestLine && at - open.LastAt < Quiet;
            int newline = rest.IndexOf((byte)'\n');
            int room = extend ? LongestLine - open!.Length : LongestLine;
            int take = Math.Min(newline >= 0 ? newline + 1 : rest.Length, room);
            if (extend) open!.Append(rest[..take], at);
            else Add(new SerialLine(at, SerialDirection.Received, rest[..take]));
            rest = rest[take..];
        }
    }

    /// <summary>Puts what was written to the port in the transcript.</summary>
    public void Sent(DateTimeOffset at, ReadOnlySpan<byte> bytes) => Add(new SerialLine(at, SerialDirection.Sent, bytes));

    /// <summary>Puts a line of the page's own in the transcript.</summary>
    public void Note(string text) => Add(SerialLine.Note(text));

    public void Clear() => Lines.Clear();

    /// <summary>The last <paramref name="count"/> lines as text: time, direction, text, and the hex beneath when asked.</summary>
    public string Text(int count, bool withHex)
    {
        var sb = new StringBuilder();
        foreach (var line in Lines.Skip(Math.Max(0, Lines.Count - count)))
        {
            sb.Append(line.Time).Append(' ').Append(line.Arrow).Append(' ').AppendLine(line.Text);
            if (withHex && line.Direction != SerialDirection.Note) sb.Append("               ").AppendLine(line.Hex);
        }
        return sb.ToString();
    }

    void Add(SerialLine line)
    {
        Lines.Add(line);
        if (Lines.Count > MostLines) Lines.RemoveAt(0);
    }
}
