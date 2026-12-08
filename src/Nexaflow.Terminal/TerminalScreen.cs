using System.Text;

namespace Nexaflow.Terminal;

/// <summary>
/// A VT100/ANSI screen buffer: what a program's output does to a grid of character cells.
/// <para>
/// Raw output (already decoded) is fed into <see cref="Feed(ReadOnlySpan{char})"/>, which interprets the escape sequences and keeps the
/// grid: each cell a character and the pen it was written with (<see cref="TerminalCell"/>), the pen being what Select Graphic Rendition
/// last set — colours from the 16 named ones to 24-bit, bold, italic, underline, inverse and the rest. The grid is the source of truth:
/// a shell edits its line by moving the cursor (cmd's prompt is drawn over what was there with a carriage return), so the text can only
/// be read back from the grid, never by stripping escapes.
/// </para>
/// <para>
/// Two ways to read it. As text — <see cref="Snapshot"/>, <see cref="CursorRowText"/> and <see cref="TakeScrollback"/> — for whatever
/// reasons about what the shell printed. And as a frame (<see cref="TakeFrame"/>) for whatever draws it: the lines that left the top since
/// the last frame and the rows written since then, each an immutable <see cref="TerminalLine"/>, so a row nothing touched is not read
/// again. Rows are held a row array each, so scrolling moves rows rather than copying every cell.
/// </para>
/// <para>
/// What a shell reports rather than draws reaches the caller as it is read: the folder it works in (OSC 7) through
/// <see cref="WorkingFolderReported"/>, and its prompt marks (OSC 133) through <see cref="ShellMarked"/>. Every other OSC — a window
/// title, a hyperlink — is read past and dropped. Not thread-safe: one writer at a time, and readers on the same side of the lock.
/// </para>
/// </summary>
public sealed class TerminalScreen
{
    // ── Grid ─────────────────────────────────────────────────────────────

    private int _cols;
    private int _rows;

    // One array of cells per row. A cell's '\0' is a cell nothing was written to.
    private TerminalCell[][] _cells;

    // Rows written since the last frame was taken, and whether every row must be read again (a resize, a buffer switch).
    private bool[] _changed;
    private bool _allChanged = true;

    // Rows the program ran on from into the next by auto-wrap, rather than ending with a line feed: a prompt and what is typed after
    // it, however long, are one line across them.
    private bool[] _wrapped;

    // Cursor position (0-based). A column of _cols is the pending wrap after the last column was written.
    private int _curRow;
    private int _curCol;

    // The pen the next character is written with (SGR).
    private TerminalStyle _pen;

    // Whether the program shows the cursor (DECTCEM, ?25).
    private bool _cursorVisible = true;

    // How the program asked for its input to be sent (DECCKM ?1, bracketed paste ?2004).
    private TerminalModes _modes;

    // Lines that have scrolled off the top of the screen, awaiting consumption as scrollback.
    private readonly Queue<TerminalLine> _scrollback = new();

    // Saved cursor position and pen (ESC 7 / ESC 8 / CSI s / CSI u)
    private int _savedRow;
    private int _savedCol;
    private TerminalStyle _savedPen;

    // Scrolling margins (0-based, inclusive); default = full screen
    private int _scrollTop;
    private int _scrollBottom;

    // DEC Line Drawing mode (ESC ( 0 / ESC ( B)
    private bool _lineDrawing;

    // Custom tab stops (column indices, 0-based)
    private readonly SortedSet<int> _tabStops = new();

    // Set when ESC ( has been seen and we are waiting for the charset byte
    private bool _awaitingCharSet;

    // Alternate screen buffer support: while it is shown, the main screen's rows are held here.
    private TerminalCell[][]? _altCells;
    private bool[]? _altWrapped;
    private int _altCurRow;
    private int _altCurCol;
    private bool _inAltBuffer;

    // ── Parser state ─────────────────────────────────────────────────────

    private readonly StringBuilder _escBuf  = new();   // accumulating escape sequence
    private bool                   _inEsc;             // inside ESC sequence
    private bool                   _inOsc;             // inside OSC (ESC ] ... BEL/ST)
    private bool                   _sawEsc;            // saw bare ESC, waiting for next byte
    private bool                   _oscEsc;            // inside OSC, saw ESC: a '\' ends it (ST)
    private bool                   _oscOverflow;       // the OSC outgrew MaxOscLength and is dropped at its end

    // An OSC longer than any report this screen reads is read past, not held.
    private const int MaxOscLength = 4096;

    // A parameter past this is read as this: no screen is that large, and a number never overflows.
    private const int MaxParameter = 65535;

    // Lines that have left the top of the main screen, ever — the number of the line on screen row 0.
    private long _linesScrolledOff;

    // ── Construction ─────────────────────────────────────────────────────

    public TerminalScreen(int cols = 220, int rows = 50)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cols, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        _cols         = cols;
        _rows         = rows;
        _cells        = NewGrid(rows, cols);
        _changed      = new bool[rows];
        _wrapped      = new bool[rows];
        _scrollTop    = 0;
        _scrollBottom = rows - 1;
        // Default tab stops every 8 columns
        for (int c = 8; c < cols; c += 8)
            _tabStops.Add(c);
    }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>The width of the grid, in cells.</summary>
    public int Columns => _cols;

    /// <summary>The height of the grid, in rows.</summary>
    public int Rows => _rows;

    /// <summary>Feed output from the program, already decoded, into the screen buffer.</summary>
    public void Feed(string raw) => Feed(raw.AsSpan());

    /// <summary>Feed output from the program, already decoded, into the screen buffer.</summary>
    public void Feed(ReadOnlySpan<char> raw)
    {
        foreach (var ch in raw)
            ProcessChar(ch);
    }

    /// <summary>
    /// Removes and returns the lines that have scrolled off the top of the screen — the terminal's scrollback — as text, trailing blanks
    /// trimmed. On-screen lines stay in the grid, so the live screen — prompt, in-progress output, full-screen programs — reads correctly
    /// through <see cref="Snapshot"/>. It drains the same lines <see cref="TakeFrame"/> does: a screen has one reader of its scrollback.
    /// </summary>
    public IReadOnlyList<string> TakeScrollback()
    {
        var result = new List<string>(_scrollback.Count);
        while (_scrollback.TryDequeue(out var line))
            result.Add(line.Words);
        return result;
    }

    /// <summary>
    /// What changed since the last frame, for whatever draws the screen: the lines that left the top, in order, each row written since —
    /// every row after a resize or a switch of buffer — and where the cursor stands. The scrollback it carries is drained, as
    /// <see cref="TakeScrollback"/> drains it.
    /// </summary>
    public TerminalFrame TakeFrame()
    {
        var scrolled = new List<TerminalLine>(_scrollback.Count);
        while (_scrollback.TryDequeue(out var line))
            scrolled.Add(line);

        var changed = new List<TerminalRowChange>();
        for (int r = 0; r < _rows; r++)
        {
            if (!_allChanged && !_changed[r]) continue;
            changed.Add(new TerminalRowChange(r, TerminalLine.From(_cells[r])));
            _changed[r] = false;
        }
        _allChanged = false;

        return new TerminalFrame(scrolled, _rows, changed, _curRow, Math.Min(_curCol, _cols - 1), _cursorVisible, _inAltBuffer, _modes);
    }

    /// <summary>The visible screen: grid rows 0..(last non-empty or cursor row), trailing blanks trimmed.</summary>
    public IReadOnlyList<string> Snapshot()
    {
        int last = _curRow;
        for (int r = _rows - 1; r >= 0; r--)
            if (ReadRow(r).Length > 0) { last = Math.Max(last, r); break; }

        var rows = new List<string>(last + 1);
        for (int r = 0; r <= last; r++) rows.Add(ReadRow(r));
        return rows;
    }

    /// <summary>Row <paramref name="row"/> of the screen as a line, its pens kept.</summary>
    public TerminalLine LineAt(int row) => TerminalLine.From(_cells[row]);

    /// <summary>
    /// True while an alternate-screen-buffer application (e.g. vi, a full-screen TUI) owns the display.
    /// Its output is the live screen, not appended scrollback, so callers should read <see cref="Snapshot"/>
    /// rather than expect line-by-line output.
    /// </summary>
    public bool IsAltScreen => _inAltBuffer;

    /// <summary>Cursor row within the visible screen (0-based).</summary>
    public int CursorRow => _curRow;

    /// <summary>Cursor column within the visible screen (0-based).</summary>
    public int CursorCol => _curCol;

    /// <summary>Whether the program shows the cursor (DECTCEM): a full-screen program hides it while it draws.</summary>
    public bool CursorVisible => _cursorVisible;

    /// <summary>How the program asked for its input to be sent.</summary>
    public TerminalModes Modes => _modes;

    /// <summary>The text of the cursor's row, trailing blanks trimmed. The row is not modified.</summary>
    public string CursorRowText => ReadRow(_curRow);

    /// <summary>
    /// The cursor's line as the program wrote it, trailing blanks trimmed: its row, after the rows above it that ran on into the next by
    /// auto-wrap — where a shell's prompt and what is typed after it stand, however far past the width they run.
    /// </summary>
    public string CursorLineText => Joined(CursorLineStartRow, _curRow);

    /// <summary>The row the cursor's line starts on: its own, or the first above it of the rows it ran on from.</summary>
    public int CursorLineStartRow
    {
        get
        {
            int first = _curRow;
            while (first > 0 && _wrapped[first - 1]) first--;
            return first;
        }
    }

    /// <summary>The line that starts on <paramref name="row"/>, as the program wrote it — its rows down to the first that did not run on
    /// into the next, joined, trailing blanks trimmed — and the row it ends on.</summary>
    public string LineFrom(int row, out int lastRow)
        {
            lastRow = Math.Clamp(row, 0, _rows - 1);
            while (lastRow < _rows - 1 && _wrapped[lastRow]) lastRow++;
            return Joined(Math.Clamp(row, 0, _rows - 1), lastRow);
        }

        private string Joined(int first, int last)
        {
            var line = new StringBuilder((last - first + 1) * _cols);
            for (int row = first; row <= last; row++)
                foreach (var cell in _cells[row]) line.Append(cell.Glyph == '\0' ? ' ' : cell.Glyph);
            return line.ToString().TrimEnd();
    }

    /// <summary>The number of the line on screen row 0, counting every line the screen has shown from 0: it grows as lines
    /// scroll off the top, so the line a <see cref="ShellMark"/> carries is on row <c>Line - TopLine</c> while it is still
    /// on the screen.</summary>
    public long TopLine => _linesScrolledOff;

    /// <summary>The shell reported the folder it works in (OSC 7). Raised from <see cref="Feed(ReadOnlySpan{char})"/>, as the report is
    /// read.</summary>
    public event Action<TerminalWorkingFolder>? WorkingFolderReported;

    /// <summary>The shell marked its prompt cycle (OSC 133). Raised from <see cref="Feed(ReadOnlySpan{char})"/>, with the cursor where
    /// the mark came.</summary>
    public event Action<ShellMark>? ShellMarked;

    /// <summary>
    /// Takes a new size in cells — what the shell is told it now has. Rows that no longer fit leave from the top into the
    /// scrollback, as lines leave a shrinking window, so the cursor's row stays on screen; each row keeps the columns that
    /// still fit; the cursor keeps its cell, pulled inside the new grid; the scroll region spans the whole screen again, and
    /// default tab stops are laid out to the new width. On the alternate screen the saved main screen is fitted the same
    /// way, and the program redraws its own screen, since the shell tells it the size changed.
    /// </summary>
    public void Resize(int cols, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cols, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        if (cols == _cols && rows == _rows) return;

        int drop = Math.Max(0, _curRow + 1 - rows);
        if (!_inAltBuffer)
        {
            for (int r = 0; r < drop; r++) _scrollback.Enqueue(TerminalLine.From(_cells[r]));
            _linesScrolledOff += drop;
        }
        _cells    = Fit(_cells, _rows, rows, cols, drop);
        _wrapped  = Fit(_wrapped, rows, drop);
        _curRow   = Math.Clamp(_curRow - drop, 0, rows - 1);
        _savedRow = Math.Clamp(_savedRow - drop, 0, rows - 1);

        if (_altCells is not null)
        {
            int altDrop = Math.Max(0, _altCurRow + 1 - rows);
            for (int r = 0; r < altDrop; r++) _scrollback.Enqueue(TerminalLine.From(_altCells[r]));
            _altCells  = Fit(_altCells, _rows, rows, cols, altDrop);
            _altWrapped = Fit(_altWrapped ?? new bool[_rows], rows, altDrop);
            _altCurRow = Math.Clamp(_altCurRow - altDrop, 0, rows - 1);
            _altCurCol = Math.Min(_altCurCol, cols - 1);
        }

        _curCol   = Math.Min(_curCol, cols - 1);
        _savedCol = Math.Min(_savedCol, cols - 1);
        _tabStops.RemoveWhere(stop => stop >= cols);
        for (int c = (_cols / 8 + 1) * 8; c < cols; c += 8) _tabStops.Add(c);

        _cols = cols;
        _rows = rows;
        _changed      = new bool[rows];
        _allChanged   = true;
        _scrollTop    = 0;
        _scrollBottom = rows - 1;
    }

    /// <summary><paramref name="cells"/> as <paramref name="rows"/> rows of <paramref name="cols"/> cells, its first
    /// <paramref name="skip"/> rows gone.</summary>
    private static TerminalCell[][] Fit(TerminalCell[][] cells, int oldRows, int rows, int cols, int skip)
    {
        var fitted = new TerminalCell[rows][];
        for (int r = 0; r < rows; r++)
        {
            fitted[r] = new TerminalCell[cols];
            if (r + skip < oldRows)
            {
                var from = cells[r + skip];
                Array.Copy(from, fitted[r], Math.Min(cols, from.Length));
            }
        }
        return fitted;
    }

    /// <summary><paramref name="flags"/> for <paramref name="rows"/> rows, its first <paramref name="skip"/> gone.</summary>
    private static bool[] Fit(bool[] flags, int rows, int skip)
    {
        var fitted = new bool[rows];
        if (skip < flags.Length) Array.Copy(flags, skip, fitted, 0, Math.Min(rows, flags.Length - skip));
        return fitted;
    }

    private static TerminalCell[][] NewGrid(int rows, int cols)
    {
        var grid = new TerminalCell[rows][];
        for (int r = 0; r < rows; r++) grid[r] = new TerminalCell[cols];
        return grid;
    }

    // ── Character processing ──────────────────────────────────────────────

    private void ProcessChar(char ch)
    {
        // ── Character-set designator (follows ESC () ──────────────────────
        if (_awaitingCharSet)
        {
            _awaitingCharSet = false;
            _lineDrawing = ch == '0';   // ESC ( 0 = DEC line drawing; ESC ( B = ASCII
            return;
        }

        // ── OSC accumulation ─────────────────────────────────────────────
        if (_inOsc)
        {
            if (_oscEsc)
            {
                _oscEsc = false;
                if (ch == '\\') { EndOsc(); return; }   // ST = ESC \
                // Any other byte after ESC abandons the OSC and starts the next escape sequence.
                AbandonOsc();
                _sawEsc = true;
                ProcessChar(ch);
                return;
            }
            if (ch == '\x07' || ch == '\x9c') EndOsc();
            else if (ch == '\x1b') _oscEsc = true;
            else if (_escBuf.Length < MaxOscLength) _escBuf.Append(ch);
            else _oscOverflow = true;
            return;
        }

        // ── ESC sequence accumulation ─────────────────────────────────────
        if (_inEsc)
        {
            _escBuf.Append(ch);

            // CSI: ESC [ ... final-byte (0x40–0x7E)
            if (_escBuf.Length == 1 && ch == '[') return;   // wait for params+final

            if (_escBuf.Length >= 2 && _escBuf[0] == '[')
            {
                if (ch >= 0x40 && ch <= 0x7E)
                {
                    ApplyCsi(_escBuf.ToString());
                    _escBuf.Clear();
                    _inEsc = false;
                }
                // else still accumulating parameter bytes
                return;
            }

            // OSC: ESC ]
            if (_escBuf.Length == 1 && ch == ']') { _inEsc = false; _inOsc = true; _escBuf.Clear(); return; }

            // Two-byte: ESC followed by any Intermediate/Final in 0x40–0x5F
            if (_escBuf.Length == 1)
            {
                Apply2ByteEsc(ch);
                _escBuf.Clear();
                _inEsc = false;
            }
            return;
        }

        // ── Bare ESC ──────────────────────────────────────────────────────
        if (_sawEsc)
        {
            _sawEsc = false;
            _inEsc  = true;
            _escBuf.Clear();
            _escBuf.Append(ch);
            // Re-process the next character as the second byte of the sequence
            if (_escBuf[0] == '[') return;   // wait for more
            if (_escBuf[0] == ']') { _inOsc = true; _escBuf.Clear(); _inEsc = false; return; }
            Apply2ByteEsc(ch);
            _escBuf.Clear();
            _inEsc = false;
            return;
        }

        if (ch == '\x1b') { _sawEsc = true; return; }

        // ── C0 controls ───────────────────────────────────────────────────
        switch (ch)
        {
            case '\r': _curCol = 0;        return;
            case '\n': _wrapped[_curRow] = false; CommitLine(); return;
            case '\b': if (_curCol > 0) _curCol = Math.Min(_curCol, _cols) - 1; return;
            case '\t':
            {
                // Advance to the next custom tab stop; fall back to end of line
                int next = _tabStops.FirstOrDefault(s => s > _curCol, _cols - 1);
                _curCol = Math.Min(next, _cols - 1);
                return;
            }
            case '\x07': /* BEL */         return;
            case '\x0f': /* SI */          return;
            case '\x0e': /* SO */          return;
        }

        // ── Printable ─────────────────────────────────────────────────────
        if (ch < ' ') return;   // remaining C0 controls ignored

        if (_curCol >= _cols)
        {
            // Auto-wrap: the row runs on into the next
            _wrapped[_curRow] = true;
            CommitLine();
        }

        // DEC Line Drawing translation
        char glyph = _lineDrawing ? MapLineDrawing(ch) : ch;
        _cells[_curRow][_curCol] = new TerminalCell(glyph, _pen);
        _changed[_curRow] = true;
        _curCol++;
    }

    // ── OSC reports ───────────────────────────────────────────────────────

    /// <summary>The OSC read to its terminator: its report is passed on unless it outgrew what is held.</summary>
    private void EndOsc()
    {
        var body = _oscOverflow ? null : _escBuf.ToString();
        AbandonOsc();
        if (body is not null) DispatchOsc(body);
    }

    private void AbandonOsc()
    {
        _inOsc       = false;
        _oscEsc      = false;
        _oscOverflow = false;
        _escBuf.Clear();
    }

    /// <summary>Passes on a working folder (OSC 7) or a prompt mark (OSC 133); any other OSC, or one that cannot be read, is
    /// dropped.</summary>
    private void DispatchOsc(string body)
    {
        int sep   = body.IndexOf(';');
        var code  = sep < 0 ? body : body[..sep];
        var value = sep < 0 ? string.Empty : body[(sep + 1)..];
        switch (code)
        {
            case "7":
                if (WorkingFolderReported is { } reported && TerminalWorkingFolder.TryParse(value, out var folder))
                    reported(folder);
                break;
            case "133":
                if (ShellMarked is { } marked && ReadShellMark(value) is { } mark)
                    marked(mark);
                break;
        }
    }

    /// <summary>An OSC 133 body — <c>A</c>, <c>B</c>, <c>C</c>, or <c>D</c> with the exit code after a <c>;</c> — as a mark at
    /// the cursor; null for any other. Options after the kind are read past.</summary>
    private ShellMark? ReadShellMark(string value)
    {
        if (value.Length == 0 || (value.Length > 1 && value[1] != ';')) return null;
        ShellMarkKind? kind = value[0] switch
        {
            'A' => ShellMarkKind.PromptStart,
            'B' => ShellMarkKind.InputStart,
            'C' => ShellMarkKind.OutputStart,
            'D' => ShellMarkKind.CommandEnd,
            _   => null,
        };
        if (kind is not { } known) return null;

        int? exitCode = null;
        if (known == ShellMarkKind.CommandEnd && value.Length > 2)
        {
            var field = value.AsSpan(2);
            int end   = field.IndexOf(';');
            if (int.TryParse(end < 0 ? field : field[..end], System.Globalization.NumberStyles.AllowLeadingSign,
                             System.Globalization.CultureInfo.InvariantCulture, out var code))
                exitCode = code;
        }
        return new ShellMark(known, exitCode, _linesScrolledOff + _curRow, Math.Min(_curCol, _cols - 1));
    }

    // ── Escape handlers ───────────────────────────────────────────────────

    /// <summary>The numbers a CSI carries, in order, as the digit runs in it; a missing one is simply not there.</summary>
    private static int[] ParseCsiParams(ReadOnlySpan<char> csi)
    {
        var result = new List<int>(4);
        int at = 0;
        while (at < csi.Length)
        {
            if (!char.IsAsciiDigit(csi[at])) { at++; continue; }
            int value = 0;
            while (at < csi.Length && char.IsAsciiDigit(csi[at]))
            {
                value = Math.Min(MaxParameter, value * 10 + (csi[at] - '0'));
                at++;
            }
            result.Add(value);
        }
        return [.. result];
    }

    private void ApplyCsi(string csi)
    {
        if (csi.Length < 2) return;
        char final = csi[^1];

        // SGR reads its own parameters: they are positional, and an empty one means 0.
        if (final == 'm')
        {
            if (csi.Length == 2 || char.IsAsciiDigit(csi[1]) || csi[1] is ';' or ':')
                _pen = SelectGraphicRendition.Apply(_pen, csi.AsSpan(1, csi.Length - 2));
            return;
        }

        var ps = ParseCsiParams(csi.AsSpan(0, csi.Length - 1));
        int p1 = ps.Length > 0 ? ps[0] : 0;
        int p2 = ps.Length > 1 ? ps[1] : 0;

        bool isPrivate = csi.Length > 1 && csi[1] == '?';

        switch (final)
        {
            // Cursor movement
            case 'A': MoveCursor(_curRow - Math.Max(1, p1), _curCol);           break;  // CUU
            case 'B': MoveCursor(_curRow + Math.Max(1, p1), _curCol);           break;  // CUD
            case 'C': _curCol = Math.Min(_cols - 1, _curCol + Math.Max(1, p1)); break;  // CUF
            case 'D': _curCol = Math.Max(0, Math.Min(_curCol, _cols - 1) - Math.Max(1, p1)); break;  // CUB
            case 'E': MoveCursor(_curRow + Math.Max(1, p1), 0);                 break;  // CNL
            case 'F': MoveCursor(_curRow - Math.Max(1, p1), 0);                 break;  // CPL
            case 'G': _curCol = Math.Min(_cols - 1, Math.Max(0, p1 - 1));       break;  // CHA
            case 'H': case 'f':                                                         // CUP / HVP
                MoveCursor(Math.Max(0, (p1 == 0 ? 1 : p1) - 1),
                           Math.Max(0, (p2 == 0 ? 1 : p2) - 1));
                break;
            case 'd': MoveCursor(Math.Max(0, p1 - 1), _curCol);                 break;  // VPA
            case 'J': EraseDisplay(p1);                                         break;  // ED
            case 'K': EraseLine(p1);                                            break;  // EL
            case 'P': DeleteChars(Math.Max(1, p1));                             break;  // DCH
            case 'X': EraseChars(Math.Max(1, p1));                              break;  // ECH
            case '@': InsertBlanks(Math.Max(1, p1));                            break;  // ICH
            case 'S': ScrollUp(Math.Max(1, p1));                                break;  // SU
            case 'T': ScrollDown(Math.Max(1, p1));                              break;  // SD
            case 'L': InsertLines(Math.Max(1, p1));                             break;  // IL
            case 'M': DeleteLines(Math.Max(1, p1));                             break;  // DL
            case 'I': TabForward(Math.Max(1, p1));                              break;  // CHT
            case 'Z': TabBackward(Math.Max(1, p1));                             break;  // CBT
            case 'g':                                                                   // TBC
                if (p1 == 0) _tabStops.Remove(_curCol);
                else if (p1 == 3) _tabStops.Clear();
                break;
            case 'r':                                                                   // DECSTBM – Set Scrolling Region
                if (!isPrivate)
                {
                    _scrollTop    = Math.Max(0,        (p1 == 0 ? 1 : p1) - 1);
                    _scrollBottom = Math.Min(_rows - 1, (p2 == 0 ? _rows : p2) - 1);
                    if (_scrollTop >= _scrollBottom) { _scrollTop = 0; _scrollBottom = _rows - 1; }
                    MoveCursor(0, 0); // DECSTBM resets cursor to home
                }
                break;
            case 's': // ANSISYSSC – Save cursor
                SaveCursor();
                break;
            case 'u': // ANSISYSRC – Restore cursor
                RestoreCursor();
                break;
            case 'p':  // DECSTR – Soft Reset (ESC [ ! p)
                if (csi.Length >= 3 && csi[^2] == '!')
                    SoftReset();
                break;
            case 'h': case 'l':
                if (isPrivate)
                    foreach (var mode in ps) ApplyPrivateMode(mode, final == 'h');
                break;
            // Ignored (device queries, window ops, etc.)
            case 'n': case 't': case 'c': case 'x':
                break;
        }
    }

    private void Apply2ByteEsc(char ch)
    {
        switch (ch)
        {
            case 'M': // RI – Reverse Index: move up, scroll down if at top margin
                if (_curRow > _scrollTop) _curRow--;
                else ScrollDown(1);
                break;
            case '7': // DECSC – Save cursor position and pen
                SaveCursor();
                break;
            case '8': // DECRC – Restore cursor position and pen
                RestoreCursor();
                break;
            case 'H': // HTS – Horizontal Tab Set
                _tabStops.Add(_curCol);
                break;
            case '(': // Designate G0 character set – wait for next byte
                _awaitingCharSet = true;
                break;
            case '=': case '>': /* keypad modes */ break;
            case 'c': /* RIS – reset */ ResetScreen(); break;
        }
    }

    private void SaveCursor()
    {
        _savedRow = _curRow;
        _savedCol = Math.Min(_curCol, _cols - 1);
        _savedPen = _pen;
    }

    private void RestoreCursor()
    {
        MoveCursor(_savedRow, _savedCol);
        _pen = _savedPen;
    }

    // ── Grid helpers ─────────────────────────────────────────────────────

    /// <summary>What an erase leaves in a cell: nothing written, and the pen's background (background colour erase).</summary>
    private TerminalCell Blank => new('\0', _pen.Erased);

    private void MarkRows(int from, int to)
    {
        for (int r = Math.Max(0, from); r <= to && r < _rows; r++) _changed[r] = true;
    }

    /// <summary>
    /// Line feed / auto-wrap: move the cursor down one row, keeping the row's content on screen. Only at the bottom margin does
    /// the region scroll, evicting its top line to the scrollback; below the region the cursor moves down until the last row. This
    /// is real-terminal behaviour — on-screen lines stay in the grid (so <see cref="Snapshot"/> renders the live screen in order)
    /// rather than being committed and cleared on every newline.
    /// </summary>
    private void CommitLine()
    {
        if (_curRow == _scrollBottom)
            ScrollRegionUp(_scrollTop, _scrollBottom, commit: true);
        else if (_curRow < _rows - 1)
            _curRow++;
        _curCol = 0;
    }

    /// <summary>Moves the rows of <paramref name="top"/>..<paramref name="bottom"/> up one, the top one leaving — into the scrollback
    /// when it is the main screen's and <paramref name="commit"/> — and a blank row arriving at the bottom.</summary>
    private void ScrollRegionUp(int top, int bottom, bool commit)
    {
        var leaving = _cells[top];
        if (commit && !_inAltBuffer && top == 0)
        {
            _scrollback.Enqueue(TerminalLine.From(leaving));
            _linesScrolledOff++;
        }
        Array.Copy(_cells, top + 1, _cells, top, bottom - top);
        Array.Copy(_wrapped, top + 1, _wrapped, top, bottom - top);
        Array.Fill(leaving, Blank);
        _cells[bottom] = leaving;
        _wrapped[bottom] = false;
        MarkRows(top, bottom);
    }

    /// <summary>Moves the rows of <paramref name="top"/>..<paramref name="bottom"/> down one, the bottom one dropped and a blank row
    /// arriving at the top.</summary>
    private void ScrollRegionDown(int top, int bottom)
    {
        var leaving = _cells[bottom];
        Array.Copy(_cells, top, _cells, top + 1, bottom - top);
        Array.Copy(_wrapped, top, _wrapped, top + 1, bottom - top);
        Array.Fill(leaving, Blank);
        _cells[top] = leaving;
        _wrapped[top] = false;
        MarkRows(top, bottom);
    }

    private void ClearRow(int row)
    {
        Array.Fill(_cells[row], Blank);
        _wrapped[row] = false;
        _changed[row] = true;
    }

    private void MoveCursor(int row, int col)
    {
        _curRow = Math.Clamp(row, 0, _rows - 1);
        _curCol = Math.Clamp(col, 0, _cols - 1);
    }

    private void ScrollUp(int n)
    {
        n = Math.Min(n, _scrollBottom - _scrollTop + 1);
        for (int i = 0; i < n; i++) ScrollRegionUp(_scrollTop, _scrollBottom, commit: true);
        // SU/SD commands do not move the cursor
    }

    private void ScrollDown(int n)
    {
        n = Math.Min(n, _scrollBottom - _scrollTop + 1);
        for (int i = 0; i < n; i++) ScrollRegionDown(_scrollTop, _scrollBottom);
        // SU/SD commands do not move the cursor
    }

    private void EraseDisplay(int mode)
    {
        switch (mode)
        {
            case 0: // from cursor to end
                EraseLine(0);
                for (int r = _curRow + 1; r < _rows; r++) ClearRow(r);
                break;
            case 1: // from start to cursor
                for (int r = 0; r < _curRow; r++) ClearRow(r);
                EraseLine(1);
                break;
            case 2: case 3: // whole screen
                for (int r = 0; r < _rows; r++) ClearRow(r);
                break;
        }
    }

    private void EraseLine(int mode)
    {
        var row = _cells[_curRow];
        int col = Math.Min(_curCol, _cols - 1);
        switch (mode)
        {
            case 0: Array.Fill(row, Blank, col, _cols - col); break;
            case 1: Array.Fill(row, Blank, 0, col + 1);       break;
            case 2: Array.Fill(row, Blank);                    break;
        }
        _changed[_curRow] = true;
    }

    private void DeleteChars(int n)
    {
        var row = _cells[_curRow];
        int col = Math.Min(_curCol, _cols - 1);
        n = Math.Min(n, _cols - col);
        Array.Copy(row, col + n, row, col, _cols - col - n);
        Array.Fill(row, Blank, _cols - n, n);
        _changed[_curRow] = true;
    }

    private void InsertBlanks(int n)
    {
        var row = _cells[_curRow];
        int col = Math.Min(_curCol, _cols - 1);
        n = Math.Min(n, _cols - col);
        Array.Copy(row, col, row, col + n, _cols - col - n);
        Array.Fill(row, Blank, col, n);
        _changed[_curRow] = true;
    }

    private void InsertLines(int n)
    {
        if (_curRow < _scrollTop || _curRow > _scrollBottom) return;
        n = Math.Min(n, _scrollBottom - _curRow + 1);
        for (int i = 0; i < n; i++) ScrollRegionDown(_curRow, _scrollBottom);
    }

    private void DeleteLines(int n)
    {
        if (_curRow < _scrollTop || _curRow > _scrollBottom) return;
        n = Math.Min(n, _scrollBottom - _curRow + 1);
        for (int i = 0; i < n; i++) ScrollRegionUp(_curRow, _scrollBottom, commit: false);
    }

    private void ResetScreen()
    {
        _pen = TerminalStyle.Default;
        for (int r = 0; r < _rows; r++) ClearRow(r);
        _curRow = 0; _curCol = 0;
        _scrollTop     = 0;
        _scrollBottom  = _rows - 1;
        _lineDrawing   = false;
        _cursorVisible = true;
        _modes         = TerminalModes.None;
        _tabStops.Clear();
        for (int c = 8; c < _cols; c += 8) _tabStops.Add(c);
    }

    private void SoftReset()
    {
        // DECSTR – reset margins, saved cursor, character set, pen and cursor visibility
        _scrollTop     = 0;
        _scrollBottom  = _rows - 1;
        _lineDrawing   = false;
        _pen           = TerminalStyle.Default;
        _cursorVisible = true;
        _savedRow = 0; _savedCol = 0; _savedPen = TerminalStyle.Default;
    }

    private void EraseChars(int n)
    {
        // ECH – overwrite n chars from cursor position with blanks
        int col = Math.Min(_curCol, _cols - 1);
        Array.Fill(_cells[_curRow], Blank, col, Math.Min(n, _cols - col));
        _changed[_curRow] = true;
    }

    private void TabForward(int n)
    {
        // CHT – advance to nth next tab stop
        for (int i = 0; i < n; i++)
        {
            if (_curCol >= _cols - 1) { _wrapped[_curRow] = true; _curCol = 0; CommitLine(); break; }
            int next = _tabStops.FirstOrDefault(s => s > _curCol, _cols - 1);
            _curCol = Math.Min(next, _cols - 1);
        }
    }

    private void TabBackward(int n)
    {
        // CBT – move to nth previous tab stop
        for (int i = 0; i < n; i++)
        {
            if (_curCol == 0) break;
            int prev = _tabStops.LastOrDefault(s => s < _curCol, 0);
            _curCol = prev;
        }
    }

    private void ApplyPrivateMode(int mode, bool enable)
    {
        switch (mode)
        {
            case 1:    // DECCKM – the cursor keys' application form
                _modes = enable ? _modes | TerminalModes.ApplicationCursorKeys : _modes & ~TerminalModes.ApplicationCursorKeys;
                break;
            case 25:   // DECTCEM – the cursor shown or hidden
                _cursorVisible = enable;
                break;
            case 2004: // bracketed paste
                _modes = enable ? _modes | TerminalModes.BracketedPaste : _modes & ~TerminalModes.BracketedPaste;
                break;
            case 47:   // Alternate screen buffer (old)
            case 1047: // Alternate screen buffer
            case 1049: // Alternate screen buffer + save/restore cursor
                if (enable) EnterAltBuffer();
                else        LeaveAltBuffer();
                break;
            // 12, 3 etc. – no grid effect
        }
    }

    private void EnterAltBuffer()
    {
        if (_inAltBuffer) return;
        // The main screen's rows are kept aside whole, and the program draws on a clear grid.
        _altCells   = _cells;
        _altWrapped = _wrapped;
        _wrapped    = new bool[_rows];
        _altCurRow  = _curRow;
        _altCurCol = _curCol;
        _inAltBuffer = true;
        _cells = NewGrid(_rows, _cols);
        _curRow = 0; _curCol = 0;
        _scrollTop = 0; _scrollBottom = _rows - 1;
        _allChanged = true;
    }

    private void LeaveAltBuffer()
    {
        if (!_inAltBuffer) return;
        // Restore main buffer
        if (_altCells != null) _cells = _altCells;
        if (_altWrapped != null) _wrapped = _altWrapped;
        _altWrapped = null;
        _curRow = _altCurRow;
        _curCol = _altCurCol;
        _inAltBuffer = false;
        _altCells    = null;
        _scrollTop = 0; _scrollBottom = _rows - 1;
        _allChanged = true;
    }

    /// <summary>Maps a printable ASCII character to its DEC Special Graphics equivalent.</summary>
    private static char MapLineDrawing(char ch) => ch switch
    {
        'j' => '┘', // ┘
        'k' => '┐', // ┐
        'l' => '┌', // ┌
        'm' => '└', // └
        'n' => '┼', // ┼
        'q' => '─', // ─
        't' => '├', // ├
        'u' => '┤', // ┤
        'v' => '┴', // ┴
        'w' => '┬', // ┬
        'x' => '│', // │
        _   => ch,
    };

    /// <summary>Read a row as a string, trailing NUL/spaces stripped.</summary>
    private string ReadRow(int row)
    {
        var cells = _cells[row];
        var sb = new StringBuilder(cells.Length);
        foreach (var cell in cells) sb.Append(cell.Glyph == '\0' ? ' ' : cell.Glyph);
        return sb.ToString().TrimEnd();
    }
}
