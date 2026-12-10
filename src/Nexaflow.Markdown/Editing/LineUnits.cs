using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// A document whose source is what its writer types — Markdown, plain text — as lines of that source: what is read is the source itself,
/// and an edit writes the source, each line of what is written a line, ended as the document ends its lines.
/// </summary>
public sealed class LineUnits : IDocumentUnits
{
    private readonly string _source;
    private readonly List<int> _starts = [0];
    private readonly string _ends;

    public LineUnits(string source)
    {
        _source = source;
        for (var at = 0; at < source.Length; at++)
            if (source[at] == '\n') _starts.Add(at + 1);

        _ends = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    /// <inheritdoc/>
    public int Count => _starts.Count;

    /// <inheritdoc/>
    public string Text => _source;

    /// <inheritdoc/>
    public string this[int index] => _source[_starts[index]..End(index)];

    /// <inheritdoc/>
    public int UnitAt(int offset)
    {
        var found = _starts.BinarySearch(Math.Clamp(offset, 0, _source.Length));
        return found >= 0 ? found : ~found - 1;
    }

    /// <inheritdoc/>
    public ContentChange? Written(int first, int last, string words)
    {
        if (first < 0 || first > Count || last < first - 1 || last >= Count) return null;

        var lines = Lined(words);

        if (last == first - 1)
            return first == Count
                ? ContentChange.Write(_source.Length, 0, _ends + lines)
                : ContentChange.Write(_starts[first], 0, lines + _ends);

        var start = _starts[first];
        var end = End(last);

        // Taken away, a line goes with its end — or, the last having none, with the end of the one before it.
        if (words.Length == 0)
        {
            if (last + 1 < Count) end = _starts[last + 1];
            else if (first > 0) start = End(first - 1);
        }

        return ContentChange.Write(start, end - start, lines);
    }

    /// <inheritdoc/>
    public (ContentChange? Change, int Count) Replaced(Regex pattern, string replacement, int first, int last)
    {
        first = Math.Max(first, 0);
        last = Math.Min(last, Count - 1);

        var writes = new List<ContentWrite>();

        for (var index = first; index <= last; index++)
            foreach (Match found in pattern.Matches(this[index]))
                writes.Add(new ContentWrite(_starts[index] + found.Index, found.Length, Lined(found.Result(replacement))));

        return writes.Count == 0 ? (null, 0) : (new ContentChange(writes, writes[0].Start), writes.Count);
    }

    /// <summary>Where the line at <paramref name="index"/> ends: before its line feed, and the return before that where it has one.</summary>
    private int End(int index)
    {
        var start = _starts[index];
        var end = index + 1 < _starts.Count ? _starts[index + 1] - 1 : _source.Length;

        return end > start && _source[end - 1] == '\r' ? end - 1 : end;
    }

    /// <summary><paramref name="words"/> with each of its lines ended as the document ends its own.</summary>
    private string Lined(string words) => words.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", _ends, StringComparison.Ordinal);
}
