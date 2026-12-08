using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Nexaflow.Terminal;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>
/// A terminal as automation sees it: a document whose text — every line shown, scrollback and screen — a screen reader reads a range at
/// a time (<see cref="ITextPatternProvider"/>) and a test reads as a value. Read-only: what goes to the shell is typed, never set. The
/// text is read from the display once for each change to it, and only when asked.
/// </summary>
internal sealed class NexaTerminalSurfaceAutomationPeer : ControlAutomationPeer, IValueProvider, ITextPatternProvider
{
    // A value past this is its last this-many characters: the newest output, which is what a reader of the value wants; the text
    // pattern reaches the rest.
    internal const int ValueChars = 65536;

    private readonly NexaTerminalSurface _surface;
    private (long Version, TerminalDisplay? Display, string Text, int[] LineStarts) _read;

    public NexaTerminalSurfaceAutomationPeer(NexaTerminalSurface owner) : base(owner)
    {
        _surface = owner;
        owner.Attach(this);
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;

    protected override string GetClassNameCore() => nameof(NexaTerminalSurface);

    // ── Value ───────────────────────────────────────────────────────────────

    public string? Value => Text.Length <= ValueChars ? Text : Text[^ValueChars..];

    public bool IsReadOnly => true;

    public void SetValue(string? value) => throw new InvalidOperationException("A terminal's output is not set: what goes to its shell is typed.");

    // ── Text ────────────────────────────────────────────────────────────────

    /// <summary>Every line shown, one per line, as it was read for the display's latest change.</summary>
    internal string Text => Read().Text;

    /// <summary>Where each line shown starts in <see cref="Text"/>.</summary>
    internal int[] LineStarts => Read().LineStarts;

    private (long Version, TerminalDisplay? Display, string Text, int[] LineStarts) Read()
    {
        var display = _surface.Display;
        if (display is null) return _read = (0, null, string.Empty, [0]);
        if (ReferenceEquals(_read.Display, display) && _read.Version == display.Version) return _read;

        var starts = new int[display.LineCount + 1];
        var text   = new System.Text.StringBuilder();
        for (int index = 0; index < display.LineCount; index++)
        {
            if (index > 0) text.Append('\n');
            starts[index] = text.Length;
            text.Append(display.LineAt(index).Words);
        }
        starts[display.LineCount] = text.Length + 1;
        return _read = (display.Version, display, text.ToString(), starts);
    }

    public ITextPatternRange DocumentRange => new TerminalTextRange(this, 0, Text.Length);

    public TextSelectionSupport SupportedTextSelection => TextSelectionSupport.None;

    public IReadOnlyList<ITextPatternRange> GetSelection() => [];

    public IReadOnlyList<ITextPatternRange> GetVisibleRanges()
    {
        var starts = LineStarts;
        int lines  = starts.Length - 1;
        if (lines == 0) return [new TerminalTextRange(this, 0, 0)];

        int first = Math.Clamp(_surface.FirstShownLine, 0, lines - 1);
        int last  = Math.Clamp(first + Math.Max(1, _surface.Cells.Rows) - 1, first, lines - 1);
        return [new TerminalTextRange(this, starts[first], Math.Min(Text.Length, starts[last + 1] - 1))];
    }

    public ITextPatternRange RangeFromChild(AutomationPeer child) => DocumentRange;

    public ITextPatternRange RangeFromPoint(Point point)
    {
        var (width, height) = _surface.CellSize;
        var window = TopLevel.GetTopLevel(_surface);
        var at     = window is not null && window.TranslatePoint(point, _surface) is { } local ? local : point;
        var starts = LineStarts;
        if (height <= 0 || starts.Length < 2) return new TerminalTextRange(this, 0, 0);

        int line   = Math.Clamp(_surface.FirstShownLine + (int)((at.Y - _surface.Padding.Top) / height), 0, starts.Length - 2);
        int column = Math.Max(0, (int)((at.X - _surface.Padding.Left) / width));
        int offset = Math.Min(starts[line] + column, starts[line + 1] - 1);
        return new TerminalTextRange(this, offset, offset);
    }

    /// <summary>Where the character at <paramref name="offset"/> stands in the window, in device-independent pixels; null off the view.</summary>
    internal Rect? BoxOf(int offset, int length)
    {
        var (width, height) = _surface.CellSize;
        var starts = LineStarts;
        int line   = Array.BinarySearch(starts, offset);
        if (line < 0) line = ~line - 1;
        line = Math.Clamp(line, 0, Math.Max(0, starts.Length - 2));

        int row = line - _surface.FirstShownLine;
        if (row < 0 || row >= _surface.Cells.Rows || TopLevel.GetTopLevel(_surface) is not { } window) return null;
        var local = new Rect(_surface.Padding.Left + ((offset - starts[line]) * width), _surface.Padding.Top + (row * height),
                             Math.Max(1, length) * width, height);
        return _surface.TranslatePoint(local.TopLeft, window) is { } corner ? new Rect(corner, local.Size) : null;
    }

    internal void ScrollToLineOf(int offset)
    {
        var starts = LineStarts;
        int line = Array.BinarySearch(starts, offset);
        if (line < 0) line = ~line - 1;
        _surface.ScrollTo(line);
    }

    public event EventHandler? TextSelectionChanged;

    public event EventHandler? TextChanged;

    /// <summary>The display changed: whoever reads the text is told.</summary>
    internal void TextChangedNow() => TextChanged?.Invoke(this, EventArgs.Empty);

    internal void SelectionChangedNow() => TextSelectionChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>A stretch of a terminal's text as automation reads it: two offsets into it, moved by characters, words, lines and the whole.</summary>
internal sealed class TerminalTextRange(NexaTerminalSurfaceAutomationPeer peer, int start, int end) : ITextPatternRange
{
    private int _start = start;
    private int _end = end;

    private string Text => peer.Text;

    private (int Start, int End) Ends
    {
        get
        {
            int length = Text.Length;
            var (low, high) = (Math.Clamp(_start, 0, length), Math.Clamp(_end, 0, length));
            return low <= high ? (low, high) : (high, low);
        }
    }

    public ITextPatternRange Clone() => new TerminalTextRange(peer, _start, _end);

    public bool Compare(ITextPatternRange range) => range is TerminalTextRange other && other.Ends == Ends;

    public int CompareEndpoints(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint)
    {
        if (targetRange is not TerminalTextRange other) throw new ArgumentException("A range of another control.", nameof(targetRange));
        return Endpoint(endpoint).CompareTo(other.Endpoint(targetEndpoint));
    }

    public void ExpandToEnclosingUnit(TextRangeUnit unit) => (_start, _end) = Enclosing(Ends.Start, unit);

    public ITextPatternRange? FindAttribute(TextRangeAttribute attribute, object? value, bool backward) => null;

    public ITextPatternRange? FindText(string text, bool backward, bool ignoreCase)
    {
        var (from, to) = Ends;
        if (text.Length == 0 || to - from < text.Length) return null;
        var comparison = ignoreCase ? StringComparison.CurrentCultureIgnoreCase : StringComparison.CurrentCulture;
        int found = backward ? Text.LastIndexOf(text, to - 1, to - from, comparison) : Text.IndexOf(text, from, to - from, comparison);
        return found < 0 ? null : new TerminalTextRange(peer, found, found + text.Length);
    }

    public object? GetAttributeValue(TextRangeAttribute attribute)
        => attribute == TextRangeAttribute.IsReadOnly ? true : TextAttributeValue.NotSupported;

    public IReadOnlyList<Rect> GetBoundingRectangles()
    {
        var (from, to) = Ends;
        var boxes = new List<Rect>();
        var text  = Text;
        int at = from;
        do
        {
            int lineEnd = text.IndexOf('\n', at);
            if (lineEnd < 0 || lineEnd > to) lineEnd = to;
            if (peer.BoxOf(at, lineEnd - at) is { } box) boxes.Add(box);
            at = lineEnd + 1;
        }
        while (at <= to && at < text.Length);
        return boxes;
    }

    public AutomationPeer GetEnclosingElement() => peer;

    public string GetText(int maxLength)
    {
        var (from, to) = Ends;
        int length = maxLength < 0 ? to - from : Math.Min(maxLength, to - from);
        return Text.Substring(from, length);
    }

    public int Move(TextRangeUnit unit, int count)
    {
        var (from, _) = Enclosing(Ends.Start, unit);
        int moved = 0, at = from;
        while (moved != count)
        {
            int next = count > 0 ? Next(at, unit) : Previous(at, unit);
            if (next == at) break;
            at = next;
            moved += Math.Sign(count);
        }
        (_start, _end) = Enclosing(at, unit);
        return moved;
    }

    public int MoveEndpointByUnit(TextRangeEndpoint endpoint, TextRangeUnit unit, int count)
    {
        int at = Endpoint(endpoint), moved = 0;
        while (moved != count)
        {
            int next = count > 0 ? Next(at, unit) : Previous(at, unit);
            if (next == at) break;
            at = next;
            moved += Math.Sign(count);
        }
        Set(endpoint, at);
        return moved;
    }

    public void MoveEndpointByRange(TextRangeEndpoint endpoint, ITextPatternRange targetRange, TextRangeEndpoint targetEndpoint)
    {
        if (targetRange is not TerminalTextRange other) throw new ArgumentException("A range of another control.", nameof(targetRange));
        Set(endpoint, other.Endpoint(targetEndpoint));
    }

    public void Select() => throw new InvalidOperationException("A terminal's text is picked out with the pointer.");

    public void AddToSelection() => throw new InvalidOperationException("A terminal picks out one stretch at a time.");

    public void RemoveFromSelection() => throw new InvalidOperationException("A terminal picks out one stretch at a time.");

    public void ScrollIntoView(bool alignToTop) => peer.ScrollToLineOf(Ends.Start);

    public IReadOnlyList<AutomationPeer> GetChildren() => [];

    private int Endpoint(TextRangeEndpoint endpoint) => endpoint == TextRangeEndpoint.Start ? Ends.Start : Ends.End;

    private void Set(TextRangeEndpoint endpoint, int at)
    {
        var (from, to) = Ends;
        if (endpoint == TextRangeEndpoint.Start) (_start, _end) = (at, Math.Max(at, to));
        else (_start, _end) = (Math.Min(from, at), at);
    }

    /// <summary>The whole <paramref name="unit"/> the place <paramref name="at"/> stands in.</summary>
    private (int Start, int End) Enclosing(int at, TextRangeUnit unit)
    {
        var text = Text;
        at = Math.Clamp(at, 0, text.Length);
        switch (unit)
        {
            case TextRangeUnit.Character or TextRangeUnit.Format:
                return (at, Math.Min(text.Length, at + 1));
            case TextRangeUnit.Word:
                return (Previous(Math.Min(text.Length, at + 1), unit), Next(at, unit));
            case TextRangeUnit.Line or TextRangeUnit.Paragraph:
            {
                int start = at == 0 ? 0 : text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
                if (at > 0 && at <= text.Length && text[at - 1] == '\n') start = at;
                int end = text.IndexOf('\n', start);
                return (start, end < 0 ? text.Length : end + 1);
            }
            default:
                return (0, text.Length);
        }
    }

    /// <summary>The start of the next <paramref name="unit"/> after <paramref name="at"/>; the end of the text when there is none.</summary>
    private int Next(int at, TextRangeUnit unit)
    {
        var text = Text;
        switch (unit)
        {
            case TextRangeUnit.Character or TextRangeUnit.Format:
                return Math.Min(text.Length, at + 1);
            case TextRangeUnit.Word:
                while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
                while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
                return at;
            case TextRangeUnit.Line or TextRangeUnit.Paragraph:
            {
                int end = text.IndexOf('\n', Math.Min(at, text.Length));
                return end < 0 ? text.Length : end + 1;
            }
            default:
                return text.Length;
        }
    }

    /// <summary>The start of the <paramref name="unit"/> before <paramref name="at"/>; the start of the text when there is none.</summary>
    private int Previous(int at, TextRangeUnit unit)
    {
        var text = Text;
        at = Math.Clamp(at, 0, text.Length);
        switch (unit)
        {
            case TextRangeUnit.Character or TextRangeUnit.Format:
                return Math.Max(0, at - 1);
            case TextRangeUnit.Word:
                while (at > 0 && char.IsWhiteSpace(text[at - 1])) at--;
                while (at > 0 && !char.IsWhiteSpace(text[at - 1])) at--;
                return at;
            case TextRangeUnit.Line or TextRangeUnit.Paragraph:
                if (at == 0) return 0;
                return text.LastIndexOf('\n', Math.Max(0, at - 2)) + 1;
            default:
                return 0;
        }
    }
}
