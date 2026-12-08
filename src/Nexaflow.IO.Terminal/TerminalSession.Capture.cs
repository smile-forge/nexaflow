namespace Nexaflow.IO.Terminal;

/// <summary>
/// What a command run for someone else — the assistant — has printed so far: <see cref="Plain"/> is what scrolled by and stands above the
/// prompt, scrollback included, with the terminal's escapes already worked out; <see cref="Screen"/> is the screen as it stands, for a
/// program drawing on the alternate screen (<see cref="FullScreen"/>). An escape in the output says neither: a pseudo-console always sends
/// them. Each is cut to its first and last lines past a bound, so a long output stays a size a model reads.
/// </summary>
public sealed record TerminalCapture(string Plain, string Screen, bool FullScreen, bool AtPrompt)
{
    /// <summary>What it printed: the plain output, or the screen when there is none.</summary>
    public string Printed => Plain.Length > 0 ? Plain : Screen;
}

// ── Running a command for someone else, and reading what it printed ──────────
//
// A capture sends a command and waits only for the display to settle — a clean prompt, or output going quiet — never for the command to
// finish. What it read is then the plain output, or the screen for a full-screen program.
public sealed partial class TerminalSession
{
    // Settled once output pauses this long.
    private static readonly TimeSpan CaptureQuiet = TimeSpan.FromMilliseconds(2500);

    // Past this many lines, a capture keeps its first and last halves.
    private const int CaptureCapLines = 120;

    private bool _capturing;
    private long _captureMark;

    // The rows above the cursor as the captured command began: an earlier command's, dropped from its output.
    private IReadOnlyList<string> _captureBefore = [];
    private TaskCompletionSource<bool>? _captureSettled;
    private Timer? _quietTimer;

    /// <summary>
    /// Runs <paramref name="command"/> and waits for the display to settle — at most <paramref name="patience"/> — then reads what it
    /// printed. <c>Settled</c> is true when the shell came back to its prompt (the command finished), false when its output went quiet or
    /// the wait ran out; once at a prompt, the shell's folder is followed first, so what a <c>cd</c> did is known.
    /// </summary>
    public async Task<(bool Settled, TerminalCapture Capture)> RunCapturedAsync(string command, TimeSpan patience, CancellationToken ct)
    {
        TaskCompletionSource<bool> settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await _onUi(() =>
        {
            CatchUp();
            _captureMark = Display.ScrollbackEnd;
            lock (_screenGate) _captureBefore = [.. _screen.Snapshot().Take(_screen.CursorRow)];
            _captureSettled = settled;
            _capturing      = true;
            ArmQuietTimer();
            SendCommand(command);
        });

        bool promptReturned;
        try
        {
            var done = await Task.WhenAny(settled.Task, Task.Delay(patience, ct));
            promptReturned = done == settled.Task && settled.Task.IsCompletedSuccessfully && settled.Task.Result;
        }
        catch (OperationCanceledException) { promptReturned = false; }
        finally
        {
            await _onUi(() =>
            {
                _capturing = false;
                _quietTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            });
        }

        if (promptReturned) await FolderSettledAsync(ct);
        return (promptReturned, await ReadCaptureAsync());
    }

    /// <summary>What the latest captured command has printed by now, and whether the shell is back at its prompt.</summary>
    public async Task<TerminalCapture> ReadCaptureAsync()
    {
        TerminalCapture? read = null;
        await _onUi(() => read = ReadCapture());
        return read ?? new TerminalCapture(string.Empty, string.Empty, false, false);
    }

    private TerminalCapture ReadCapture()
    {
        CatchUp();
        IReadOnlyList<string> screenLines;
        IReadOnlyList<string> above;
        bool fullScreen;
        lock (_screenGate)
        {
            screenLines = _screen.Snapshot();
            above       = AbovePrompt(screenLines);
            fullScreen  = _screen.IsAltScreen;
        }

        var plainLines = new List<string>(Display.ScrollbackSince(_captureMark));
        plainLines.AddRange(above);

        // What was on screen already heads the capture unless the command cleared it; only an exact match is dropped.
        int earlier = 0;
        while (earlier < _captureBefore.Count && earlier < plainLines.Count
               && plainLines[earlier].TrimEnd() == _captureBefore[earlier].TrimEnd())
            earlier++;
        if (earlier == _captureBefore.Count) plainLines.RemoveRange(0, earlier);

        // Drop the trailing fresh prompt / blank lines so plain output is just the command's output.
        while (plainLines.Count > 0 &&
               (plainLines[^1].Trim().Length == 0
                || (!_marksPrompts && Dialect.ReadPrompt(plainLines[^1]) is { IsBare: true })))
            plainLines.RemoveAt(plainLines.Count - 1);

        return new TerminalCapture(Cap(string.Join("\n", plainLines).TrimEnd()), Cap(string.Join("\n", screenLines).TrimEnd()),
                                   fullScreen, _atPrompt);
    }

    /// <summary>The screen's rows above the prompt a marking shell is at — the row the prompt starts on cut where it starts; for any
    /// other shell the whole screen, its trailing prompt left to the caller. Called inside the screen's gate.</summary>
    private IReadOnlyList<string> AbovePrompt(IReadOnlyList<string> rows)
    {
        if (!(_marksPrompts && _atPrompt && _promptStart is { } start)) return rows;
        int row = (int)(start.Line - _screen.TopLine);
        if (row < 0) return [];
        if (row >= rows.Count) return rows;

        var above = rows.Take(row).ToList();
        if (start.Column > 0) above.Add(rows[row][..Math.Min(start.Column, rows[row].Length)]);
        return above;
    }

    private void ArmQuietTimer()
    {
        _quietTimer ??= new Timer(_ => _captureSettled?.TrySetResult(false));
        _quietTimer.Change(CaptureQuiet, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Output came while a capture waits: it settles only once output stops.</summary>
    private void CaptureHeardOutput()
    {
        if (_capturing) _quietTimer?.Change(CaptureQuiet, Timeout.InfiniteTimeSpan);
    }

    private static string Cap(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length <= CaptureCapLines) return text;
        var head = string.Join("\n", lines.Take(CaptureCapLines / 2));
        var tail = string.Join("\n", lines.Skip(lines.Length - CaptureCapLines / 2));
        return $"{head}\n… ({lines.Length - CaptureCapLines} lines elided) …\n{tail}";
    }
}
