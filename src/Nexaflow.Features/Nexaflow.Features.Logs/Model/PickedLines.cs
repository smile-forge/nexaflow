namespace Nexaflow.Features.Logs.Model;

/// <summary>
/// The lines of a log a reader picked out, numbered as lines of the whole log from one — so a line stays picked out whatever is read in before
/// it, or however a window onto a long log moves.
/// </summary>
public sealed class PickedLines
{
    private readonly SortedSet<long> _lines = [];

    /// <summary>The lines picked out, in file order.</summary>
    public IReadOnlySet<long> Numbers => _lines;

    /// <summary>How many lines are picked out.</summary>
    public int Count => _lines.Count;

    /// <summary>Whether line <paramref name="line"/> is picked out.</summary>
    public bool Contains(long line) => _lines.Contains(line);

    /// <summary>Picks out line <paramref name="line"/>, or lets it go where it was picked out.</summary>
    public void Toggle(long line)
    {
        if (!_lines.Remove(line)) _lines.Add(line);
    }

    /// <summary>Lets every line go.</summary>
    public void Clear() => _lines.Clear();

    /// <summary>Moves every line picked out on by <paramref name="lines"/> — as many as were put before them.</summary>
    /// <returns>Whether any line moved.</returns>
    public bool Shift(long lines)
    {
        if (lines == 0 || _lines.Count == 0) return false;

        var moved = _lines.Select(line => line + lines).ToList();
        _lines.Clear();
        _lines.UnionWith(moved);
        return true;
    }

    /// <summary>The lines picked out that a log of <paramref name="lineCount"/> lines holds, in file order.</summary>
    public IEnumerable<long> Within(long lineCount) => _lines.Where(line => line >= 1 && line <= lineCount);
}
