using System.Text;

namespace Nexaflow.Terminal;

/// <summary>A place in a terminal's display: a line by its number (<see cref="TerminalDisplay.FirstLineNumber"/> on), and a column.</summary>
public readonly record struct TerminalPoint(long Line, int Column) : IComparable<TerminalPoint>
{
    public int CompareTo(TerminalPoint other) => Line != other.Line ? Line.CompareTo(other.Line) : Column.CompareTo(other.Column);

    public static bool operator <(TerminalPoint a, TerminalPoint b) => a.CompareTo(b) < 0;
    public static bool operator >(TerminalPoint a, TerminalPoint b) => a.CompareTo(b) > 0;
    public static bool operator <=(TerminalPoint a, TerminalPoint b) => a.CompareTo(b) <= 0;
    public static bool operator >=(TerminalPoint a, TerminalPoint b) => a.CompareTo(b) >= 0;
}

/// <summary>What one change to a display did: lines that joined the scrollback, lines that left it, and whether the screen took a new
/// height — so a view that is scrolled back can stay on what it shows.</summary>
public sealed record TerminalDisplayChange(int Appended, int Dropped, bool Resized);

/// <summary>
/// A terminal as it is shown: the lines that scrolled off the top, kept up to <see cref="Capacity"/> and the oldest let go past it, above
/// the screen's rows, and the cursor among them. One list of lines to a reader — <see cref="LineAt"/> from 0 to <see cref="LineCount"/>,
/// the screen's rows last — each an immutable <see cref="TerminalLine"/> that stays the same object until its row is written again.
/// <para>
/// Every line also has a number that never changes while it is held (<see cref="FirstLineNumber"/> is line 0's): a line moving from the
/// screen's top into the scrollback keeps its number, and a line let go takes its number with it, so a selection or a mark made by number
/// stays on the words it was made on.
/// </para>
/// <para>
/// Caught up a frame at a time (<see cref="Apply"/>) on the thread that shows it, which is told of each change (<see cref="Changed"/>).
/// Not thread-safe: one thread reads and changes it.
/// </para>
/// </summary>
public sealed class TerminalDisplay
{
    /// <summary>How many lines of scrollback a display keeps unless told otherwise.</summary>
    public const int DefaultCapacity = 10_000;

    private readonly TerminalLine[] _ring;
    private int _oldest;
    private int _count;
    private long _dropped;

    private TerminalLine[] _screen = [];
    private int _cursorRow;

    public TerminalDisplay(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _ring = new TerminalLine[capacity];
    }

    /// <summary>The most scrollback lines kept.</summary>
    public int Capacity => _ring.Length;

    /// <summary>The lines kept above the screen.</summary>
    public int ScrollbackCount => _count;

    /// <summary>The screen's rows.</summary>
    public int ScreenRows => _screen.Length;

    /// <summary>Every line shown: the scrollback, then the screen.</summary>
    public int LineCount => _count + _screen.Length;

    /// <summary>The number of the line at index 0: every line ever let go of before it.</summary>
    public long FirstLineNumber => _dropped;

    /// <summary>The number the next line to join the scrollback will have: the screen's top row's.</summary>
    public long ScrollbackEnd => _dropped + _count;

    /// <summary>The index of the line the cursor is on.</summary>
    public int CursorLine => _count + _cursorRow;

    /// <summary>The column the cursor is in.</summary>
    public int CursorColumn { get; private set; }

    /// <summary>Whether the program shows the cursor.</summary>
    public bool CursorVisible { get; private set; } = true;

    /// <summary>Whether a full-screen program owns the screen (the alternate buffer).</summary>
    public bool IsAltScreen { get; private set; }

    /// <summary>How the program asked for its input to be sent: what a key or a paste turns into.</summary>
    public TerminalModes Modes { get; private set; }

    /// <summary>Counts every change, so what reads the whole display can tell whether it is still what it read.</summary>
    public long Version { get; private set; }

    /// <summary>Raised after each change, on the thread that made it.</summary>
    public event EventHandler<TerminalDisplayChange>? Changed;

    /// <summary>The line at <paramref name="index"/>: the scrollback's from 0, then the screen's rows.</summary>
    public TerminalLine LineAt(int index)
    {
        if (index < 0 || index >= LineCount) throw new ArgumentOutOfRangeException(nameof(index), index, "No line is shown there.");
        return index < _count ? _ring[(_oldest + index) % _ring.Length] : _screen[index - _count];
    }

    /// <summary>The line numbered <paramref name="number"/>; null when it has been let go of, or is not there yet.</summary>
    public TerminalLine? LineNumbered(long number)
    {
        long index = number - _dropped;
        return index >= 0 && index < LineCount ? LineAt((int)index) : null;
    }

    /// <summary>The index of the line numbered <paramref name="number"/>, kept within the lines shown.</summary>
    public int IndexOf(long number) => (int)Math.Clamp(number - _dropped, 0, Math.Max(0, LineCount - 1));

    /// <summary>
    /// Catches up with a screen: the lines that left its top join the scrollback — the oldest let go past <see cref="Capacity"/> — the
    /// screen takes the frame's height, its changed rows read as they now do, and the cursor stands where the frame says.
    /// </summary>
    public void Apply(TerminalFrame frame)
    {
        int dropped = 0;
        foreach (var line in frame.Scrolled) dropped += Keep(line);

        bool resized = frame.Rows != _screen.Length;
        if (resized)
        {
            var screen = new TerminalLine[frame.Rows];
            Array.Fill(screen, TerminalLine.Empty);
            Array.Copy(_screen, screen, Math.Min(_screen.Length, screen.Length));
            _screen = screen;
        }
        foreach (var (row, line) in frame.Changed)
            if (row < _screen.Length) _screen[row] = line;

        bool moved = _cursorRow != frame.CursorRow || CursorColumn != frame.CursorColumn || CursorVisible != frame.CursorVisible
                     || IsAltScreen != frame.AltScreen || Modes != frame.Modes;
        _cursorRow     = Math.Clamp(frame.CursorRow, 0, Math.Max(0, _screen.Length - 1));
        CursorColumn   = frame.CursorColumn;
        CursorVisible  = frame.CursorVisible;
        IsAltScreen    = frame.AltScreen;
        Modes          = frame.Modes;

        if (frame.IsQuiet && !resized && !moved) return;
        Raise(frame.Scrolled.Count, dropped, resized);
    }

    /// <summary>A line the terminal itself writes — a shell that failed to start, a folder it cannot reach — joining the scrollback
    /// above the screen, in <paramref name="style"/>.</summary>
    public void Note(string text, TerminalStyle style = default)
    {
        int dropped = Keep(TerminalLine.Of(text, style));
        Raise(1, dropped, false);
    }

    /// <summary>Lets go of every scrollback line; the screen stays.</summary>
    public void ClearScrollback()
    {
        if (_count == 0) return;
        int dropped = _count;
        Array.Clear(_ring);
        _dropped += _count;
        _oldest = 0;
        _count  = 0;
        Raise(0, dropped, false);
    }

    /// <summary>What every line reads as, one per line, the blank ones after the last that says something left out.</summary>
    public string Text() => Join(0, LineCount);

    /// <summary>What the screen reads as, as far as its last line that says something or the cursor's, whichever is lower — the text a
    /// program has on screen now.</summary>
    public string ScreenText()
    {
        int last = _cursorRow;
        for (int row = _screen.Length - 1; row > last; row--)
            if (_screen[row].Words.Length > 0) { last = row; break; }
        return _screen.Length == 0 ? string.Empty : Join(_count, Math.Min(_screen.Length, last + 1));
    }

    /// <summary>The scrollback lines numbered <paramref name="number"/> and on, as text — what joined it since that number was the end.</summary>
    public IReadOnlyList<string> ScrollbackSince(long number)
    {
        var lines = new List<string>();
        for (long at = Math.Max(number, _dropped); at < ScrollbackEnd; at++) lines.Add(LineAt((int)(at - _dropped)).Words);
        return lines;
    }

    /// <summary>
    /// The words from <paramref name="from"/> up to <paramref name="to"/> (exclusive), either way round: the first line from its column,
    /// the last up to its column, the lines between whole, each without trailing blanks — what a selection copies.
    /// </summary>
    public string TextBetween(TerminalPoint from, TerminalPoint to)
    {
        if (from > to) (from, to) = (to, from);
        var text = new StringBuilder();
        for (long number = Math.Max(from.Line, _dropped); number <= to.Line; number++)
        {
            if (LineNumbered(number) is not { } line) break;
            int start = number == from.Line ? Math.Min(from.Column, line.Text.Length) : 0;
            int end   = number == to.Line ? Math.Clamp(to.Column, start, line.Text.Length) : line.Text.Length;
            if (number > Math.Max(from.Line, _dropped)) text.Append('\n');
            text.Append(line.Text.AsSpan(start, end - start).TrimEnd());
        }
        return text.ToString();
    }

    private string Join(int fromIndex, int count)
    {
        int last = fromIndex + count - 1;
        while (last >= fromIndex && LineAt(last).Words.Length == 0) last--;
        var text = new StringBuilder();
        for (int index = fromIndex; index <= last; index++)
        {
            if (index > fromIndex) text.Append('\n');
            text.Append(LineAt(index).Words);
        }
        return text.ToString();
    }

    /// <summary>Puts <paramref name="line"/> at the end of the scrollback; 1 when the oldest had to go to make room for it.</summary>
    private int Keep(TerminalLine line)
    {
        if (_count < _ring.Length)
        {
            _ring[(_oldest + _count) % _ring.Length] = line;
            _count++;
            return 0;
        }
        _ring[_oldest] = line;
        _oldest = (_oldest + 1) % _ring.Length;
        _dropped++;
        return 1;
    }

    private void Raise(int appended, int dropped, bool resized)
    {
        Version++;
        Changed?.Invoke(this, new TerminalDisplayChange(appended, dropped, resized));
    }
}
