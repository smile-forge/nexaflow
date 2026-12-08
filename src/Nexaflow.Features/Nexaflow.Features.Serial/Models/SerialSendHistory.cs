namespace Nexaflow.Features.Serial.Models;

/// <summary>
/// The lines sent from the page, newest last, to step back through as a terminal's history is: older, then newer, and
/// past the newest back to what was being typed before the stepping began. A line sent twice running is kept once.
/// </summary>
public sealed class SerialSendHistory
{
    public const int MostLines = 100;

    readonly List<string> _lines = [];
    int _at;          // where the stepping stands: _lines.Count when it is on the line being typed
    string _typed = "";

    public IReadOnlyList<string> Lines => _lines;

    /// <summary>A line was sent: it becomes the newest, and the stepping starts again from what is typed next.</summary>
    public void Remember(string line)
    {
        if (line.Length > 0 && (_lines.Count == 0 || _lines[^1] != line))
        {
            _lines.Add(line);
            if (_lines.Count > MostLines) _lines.RemoveAt(0);
        }
        _at = _lines.Count;
        _typed = "";
    }

    /// <summary>The line before the one shown, or null at the oldest. <paramref name="shown"/> is kept, the first step back,
    /// as what <see cref="Newer"/> returns to.</summary>
    public string? Older(string shown)
    {
        if (_at == 0) return null;
        if (_at == _lines.Count) _typed = shown;
        return _lines[--_at];
    }

    /// <summary>The line after the one shown — past the newest, what was typed before stepping back — or null when not stepping.</summary>
    public string? Newer()
    {
        if (_at >= _lines.Count) return null;
        return ++_at == _lines.Count ? _typed : _lines[_at];
    }
}
