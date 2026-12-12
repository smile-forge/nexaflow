using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Terminal;

namespace Nexaflow.IO.Terminal;

/// <summary>
/// One shell's life in a terminal, with no view: started by the <see cref="TerminalShellRoute"/> it is given — cmd in ConPTY on this
/// computer, a location's shell elsewhere — and followed for as long as it runs. Its output is decoded and fed to a VT screen off the UI
/// thread, and the <see cref="Display"/> a surface draws catches up once per turn of the UI thread however much arrived meanwhile, so a
/// flood of output costs one frame, not one per chunk. It knows when the shell is back at its prompt — from the marks a shell sets
/// (OSC 133), or from how the dialect reads the cursor's row — and so when a command is running (<see cref="IsBusy"/>); where the shell
/// is, as its host says (<see cref="CurrentFolder"/>), never as anything it prints; and what was typed at the prompt when Enter is
/// pressed. How to speak to the shell — clearing a half-typed line, phrasing a <c>cd</c> — is its route's <see cref="Dialect"/>.
/// <para>
/// Everything it raises, and every member but <see cref="Display"/>'s source, is on the UI thread: <paramref name="onUi"/> is how it gets
/// there, and is the only way it touches one.
/// </para>
/// </summary>
public sealed partial class TerminalSession : ObservableObject, IDisposable
{
    // The screen's bounds in cells: a collapsed pane still gives the shell room to print, and a vast one stays a size a pseudo-console
    // takes.
    public const int MinColumns = 20, MinRows = 5, MaxColumns = 1000, MaxRows = 500;

    private readonly Lock _transportGate = new();
    private ITerminalTransport? _transport;             // null until the launcher hands it over
    private readonly List<string> _pendingInput = [];    // typed before the shell was there

    // Output arrives as raw bytes and a code point may straddle two chunks, so one decoder carries what is left over.
    private readonly Decoder _decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetDecoder();

    private readonly TerminalShellRoute _route;
    private readonly Func<Action, Task> _onUi;

    // The screen is fed on the transport's reader thread and read on the UI thread: this gate is the screen's, and the marks it read.
    private readonly Lock _screenGate = new();
    private readonly TerminalScreen _screen;
    private readonly List<ShellMark> _marks = [];

    // 1 while a frame is on its way to the UI thread, so a burst of output asks for one; 1 once output has come since the last frame.
    private int _framePending;
    private int _heard;

    private int _cols;
    private int _rows;
    private bool _busy;

    // True while the cursor row is a bare shell prompt (vs. a command running / output flowing).
    private bool _atPrompt;

    // Set once the shell marks its prompt cycle (OSC 133): from then on its marks, not how a prompt looks, say where it is.
    private bool _marksPrompts;

    // Where the latest prompt started (A) and where typing starts after it (B), on the screen's line numbering.
    private ShellMark? _promptStart;
    private ShellMark? _inputStart;

    private readonly CancellationTokenSource _closing = new();
    private bool _disposed;

    /// <param name="route">The shell this runs — what starts it, how to speak to it, and where it starts.</param>
    /// <param name="onUi">Runs an action on the UI thread, completing once it has run.</param>
    /// <param name="columns">The width the shell starts at, until <see cref="Resize"/> says how much room there is.</param>
    /// <param name="rows">The height the shell starts at, likewise.</param>
    /// <param name="scrollbackLines">How many lines that scrolled off the top the display keeps.</param>
    public TerminalSession(TerminalShellRoute route, Func<Action, Task> onUi, int columns = 120, int rows = 30,
                           int scrollbackLines = TerminalDisplay.DefaultCapacity)
    {
        _route  = route;
        _onUi   = onUi;
        _cols   = Math.Clamp(columns, MinColumns, MaxColumns);
        _rows   = Math.Clamp(rows, MinRows, MaxRows);
        _screen = new TerminalScreen(_cols, _rows);
        _screen.ShellMarked += _marks.Add;   // raised while the screen is fed, inside its gate
        Display = new TerminalDisplay(scrollbackLines);
        _currentFolder = route.StartFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    /// <summary>What the terminal shows: the scrollback and the screen, caught up on the UI thread.</summary>
    public TerminalDisplay Display { get; }

    /// <summary>The shell this runs: what started it, how to speak to it, and the file system its folders are named in.</summary>
    public TerminalShellRoute Route => _route;

    /// <summary>How to speak to the shell this runs.</summary>
    public TerminalShellDialect Dialect => _route.Dialect;

    /// <summary>The size the shell was last told, in cells.</summary>
    public (int Columns, int Rows) Size => (_cols, _rows);

    /// <summary>The shell's start — done once the launcher has handed over the transport, or failed.</summary>
    public Task Started { get; private set; } = Task.CompletedTask;

    /// <summary>The shell's programs being listed, once it has started.</summary>
    public Task CommandsListed { get; private set; } = Task.CompletedTask;

    /// <summary>The shell's environment as its host knows it, once the shell is there; null for this computer's own shell.</summary>
    public IShellEnvironment? ShellEnvironment { get; private set; }

    /// <summary>Whether the shell is there to be spoken to.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The shell is not coming: it never started, or it has exited. False while it is still starting, when what is typed waits for it.</summary>
    public bool HasEnded => Started.IsCompleted && !IsRunning;

    /// <summary>True while the most recently sent command is still running.</summary>
    public bool IsBusy
    {
        get => _busy;
        private set => SetProperty(ref _busy, value);
    }

    /// <summary>Whether the cursor stands at the shell's prompt, nothing running.</summary>
    public bool AtPrompt => _atPrompt;

    /// <summary>The exit code the shell gave for the command that last ended (OSC 133 <c>D</c>); null while one runs, when none has
    /// ended, or when the shell gives none — cmd marks no prompts.</summary>
    public int? LastExitCode { get; private set; }

    /// <summary>
    /// What is typed at the shell's prompt now, and where the cursor stands in it — read from where the shell marked typing to start (OSC 133
    /// <c>B</c>) to the cursor, across the rows it wraps over. Null while no prompt waits, a full-screen program has the screen, or the shell
    /// marks no prompts to read it from. What a page that suggests as the person types reads.
    /// </summary>
    public TerminalTypedLine? TypedLine
    {
        get
        {
            lock (_screenGate)
            {
                if (!_atPrompt || !_marksPrompts || _inputStart is not { } start || _screen.IsAltScreen) return null;
                long row = start.Line - _screen.TopLine;
                if (row < 0 || row > _screen.CursorRow) return null;

                var text  = _screen.LineFrom((int)row, out _);
                var typed = start.Column < text.Length ? text[start.Column..] : string.Empty;
                int caret = (int)(_screen.CursorRow - row) * _screen.Columns + _screen.CursorCol - start.Column;
                if (caret < 0) return null;
                // The screen keeps no trailing blanks, but a space typed before the cursor is part of what was typed.
                return new TerminalTypedLine(caret > typed.Length ? typed.PadRight(caret) : typed, caret);
            }
        }
    }

    /// <summary>The shell has started and its host has said what its environment is (null for this computer's own shell).</summary>
    public event Action<IShellEnvironment?>? Ready;

    /// <summary>The shell is back at a prompt. True when it is the shell's own — one it marks, or the kind that shows a folder — and
    /// not a bare <c>&gt;</c> some other program may print.</summary>
    public event Action<bool>? PromptReturned;

    /// <summary>A command line was run — sent from outside, or typed and entered at the prompt — as history keeps it.</summary>
    public event Action<string>? CommandRan;

    /// <summary>The display caught up with output the shell wrote.</summary>
    public event Action? OutputArrived;

    // ── Starting ──────────────────────────────────────────────────────────

    /// <summary>Starts the shell in the route's start folder, with <paramref name="variables"/> laid over its environment.</summary>
    public Task Start(IReadOnlyDictionary<string, string>? variables)
    {
        return Started = StartAsync(new TerminalLaunch(_route.StartFolder, variables is { Count: > 0 } ? variables : null, _cols, _rows));
    }

    /// <summary>
    /// Launches the shell and takes its transport: its output, failure and exit are followed, what was typed before it was there is
    /// sent, and a size settled on meanwhile is passed on. A launch that fails is noted on the display, as a transport failure is.
    /// </summary>
    private async Task StartAsync(TerminalLaunch launch)
    {
        ITerminalTransport transport;
        try { transport = await _route.Launcher.LaunchAsync(launch, _closing.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            OnTransportFailed(e.Message);
            return;
        }

        string[] pending;
        lock (_transportGate)
        {
            if (_disposed)
            {
                transport.Dispose();
                return;
            }
            _transport = transport;
            pending    = [.. _pendingInput];
            _pendingInput.Clear();
        }

        transport.Output += OnTransportOutput;
        transport.Failed += OnTransportFailed;
        transport.Exited += OnTransportExited;
        foreach (var text in pending) transport.Write(Encoding.UTF8.GetBytes(text));
        if ((_cols, _rows) != (launch.Columns, launch.Rows)) transport.Resize(_cols, _rows);
        CommandsListed = ListShellCommandsAsync();
        _ = KeepFollowingFolderAsync(_closing.Token);
        await _onUi(() =>
        {
            if (_disposed) return;
            IsRunning        = true;
            ShellEnvironment = transport.ShellEnvironment;
            Ready?.Invoke(ShellEnvironment);
        });
    }

    // ── Speaking to the shell ─────────────────────────────────────────────

    /// <summary>Sends <paramref name="text"/> as typed; before the shell is there it waits, and goes once it is.</summary>
    public void Send(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        ITerminalTransport? transport;
        lock (_transportGate)
        {
            transport = _transport;
            if (transport is null)
            {
                if (!_disposed) _pendingInput.Add(text);
                return;
            }
        }
        transport.Write(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>
    /// Runs <paramref name="command"/> as written: at a prompt it first empties the line, so the command is never joined onto what was
    /// half-typed, then sends it with a carriage return. A blank one is not sent.
    /// </summary>
    public void SendCommand(string command)
    {
        var trimmed = command.Trim();
        if (trimmed.Length == 0) return;

        LastExitCode = null;
        CommandRan?.Invoke(trimmed);
        if (_atPrompt) Send(Dialect.ClearInputLine);
        IsBusy    = true;
        _atPrompt = false;
        Send(trimmed + "\r");
    }

    /// <summary>
    /// Enter, pressed in the console. What is typed there is the shell's, whatever it reads like: at a prompt the line runs and is
    /// reported as a command, while a program runs Enter is simply forwarded — what was typed may be a password, and is kept nowhere.
    /// </summary>
    public void Enter()
    {
        if (_atPrompt)
        {
            // What was typed may not be on the screen yet — a shell echoes keys as it reads them — so the line is read once the shell
            // has echoed the line break (ReadEntered), from where it starts.
            lock (_screenGate) _entered = EnteredLineStart();
            IsBusy    = true;
            _atPrompt = false;
        }
        Send("\r");
    }

    // Where the line entered at a prompt starts, while the shell has not yet echoed its line break: the line number of its first row,
    // and the column typing starts at where the shell marked it (OSC 133 B); without a mark, the dialect reads where the prompt ends.
    private (long Line, int? Column)? _entered;

    /// <summary>Where the line at the cursor starts, and where typing starts on it when a marking shell said. Inside the screen's gate.</summary>
    private (long Line, int? Column) EnteredLineStart()
        => _marksPrompts && _inputStart is { } start && start.Line >= _screen.TopLine && start.Line - _screen.TopLine <= _screen.CursorRow
            ? (start.Line, start.Column)
            : (_screen.TopLine + _screen.CursorLineStartRow, null);

    /// <summary>
    /// The command a line entered at a prompt ran, once the shell has echoed its line break and moved past it; null while it has not.
    /// Empty when the line is gone — scrolled away, or a full-screen program took the screen — so nothing is kept. Inside the screen's gate.
    /// </summary>
    private string? ReadEntered((long Line, int? Column) entered)
        {
            long row = entered.Line - _screen.TopLine;
            if (row < 0 || row >= _screen.Rows || _screen.IsAltScreen) return string.Empty;

            var text = _screen.LineFrom((int)row, out int lastRow);
            if (_screen.CursorRow <= lastRow) return null;   // not echoed yet

            var typed = entered.Column is { } column
                ? column < text.Length ? text[column..] : string.Empty
                : text[(Dialect.ReadPrompt(text)?.InputColumn ?? 0)..];
            return TerminalEnterRouting.Decide(typed).Text;
        }

    /// <summary>Interrupts the running program (Ctrl+C), or empties the line at a prompt.</summary>
    public void Interrupt()
    {
        CurrentTransport()?.Interrupt();
        IsBusy = false;
    }

    /// <summary>Ends the foreground command's process tree, keeping the shell — for a command that ignored Ctrl+C. There is deliberately
    /// no automatic timeout: a long, silent command is left to run.</summary>
    public void TerminateForeground()
    {
        CurrentTransport()?.TerminateForeground();
        IsBusy = false;
    }

    /// <summary>
    /// Tells the shell the size there is room for, in cells, kept between a small and a large bound: the screen takes it — rows that no
    /// longer fit move into the scrollback — and the shell, which redraws for it. Called on the UI thread.
    /// </summary>
    public void Resize(int columns, int rows)
    {
        columns = Math.Clamp(columns, MinColumns, MaxColumns);
        rows    = Math.Clamp(rows, MinRows, MaxRows);
        if (columns == _cols && rows == _rows) return;

        _cols = columns;
        _rows = rows;
        lock (_screenGate) _screen.Resize(columns, rows);
        CatchUp();
        CurrentTransport()?.Resize(columns, rows);
    }

    /// <summary>A line the terminal itself writes above the screen — not the shell's output.</summary>
    public void Note(string text, TerminalStyle style = default) => Display.Note(text, style);

    /// <summary>
    /// What a line typed in the AI bar is, for this shell — by its built-ins and the programs its host has: a command to run, a request
    /// for the assistant, or unclear.
    /// </summary>
    public ConsoleLineVerdict JudgeLine(string input) => CommandClassifier.JudgeLine(input, name => Dialect.KnowsCommand(name, _shellCommands));

    private volatile IReadOnlySet<string> _shellCommands = System.Collections.Frozen.FrozenSet<string>.Empty;

    /// <summary>Asks the launcher what the shell runs by name. Without an answer the built-ins stand, and more lines are unclear.</summary>
    private async Task ListShellCommandsAsync()
    {
        try
        {
            _shellCommands = await _route.Launcher.ListCommandsAsync(_closing.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* closed */ }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning($"The shell's commands could not be listed: {e.Message}");
        }
    }

    private ITerminalTransport? CurrentTransport()
    {
        lock (_transportGate) return _transport;
    }

    // ── The shell's output ────────────────────────────────────────────────

    /// <summary>Decodes a chunk of the shell's output — carrying a code point split across chunks to the next — and feeds it to the
    /// screen, here on the transport's reader thread; the display catches up on the UI thread, once for whatever arrived meanwhile.</summary>
    private void OnTransportOutput(ReadOnlyMemory<byte> chunk)
    {
        var bytes = chunk.Span;
        int needed = _decoder.GetCharCount(bytes, flush: false);
        if (needed == 0) return;

        var rented = System.Buffers.ArrayPool<char>.Shared.Rent(needed);
        try
        {
            int count = _decoder.GetChars(bytes, rented, flush: false);
            lock (_screenGate) _screen.Feed(rented.AsSpan(0, count));
        }
        finally
        {
            System.Buffers.ArrayPool<char>.Shared.Return(rented);
        }

        Volatile.Write(ref _heard, 1);
        if (Interlocked.Exchange(ref _framePending, 1) == 0) _ = _onUi(CatchUp);
    }

    /// <summary>
    /// Brings the display up to the screen, on the UI thread: the lines that left the top and the rows written since the last frame. Then
    /// what the output said is followed — the marks a shell set, in order, and for a shell that sets none, a bare prompt back on the
    /// cursor's row — and the host is asked where the shell now is.
    /// </summary>
    private void CatchUp()
    {
        Volatile.Write(ref _framePending, 0);
        if (_disposed) return;

        TerminalFrame frame;
        ShellMark[] marks;
        string cursorRow;
        string? entered = null;
        lock (_screenGate)
        {
            frame     = _screen.TakeFrame();
            marks     = [.. _marks];
            cursorRow = _screen.CursorLineText;
            _marks.Clear();
            if (_entered is { } line && ReadEntered(line) is { } command)
            {
                _entered = null;
                entered  = command;
            }
        }

        // Before the marks are followed: a prompt in this output ends a capture, which then waits for the folder asked for here.
        bool heard = Interlocked.Exchange(ref _heard, 0) == 1;
        if (heard) FollowFolder();
        Display.Apply(frame);
        if (entered is { Length: > 0 }) CommandRan?.Invoke(entered);
        foreach (var mark in marks) OnShellMarked(mark);
        if (!heard) return;

        CaptureHeardOutput();
        OutputArrived?.Invoke();

        // A shell that marks its prompts says itself when one returns. For one that does not, a bare prompt on the cursor row means the
        // previous command finished — handled once per prompt, and not while the user is mid-typing: the row then ends with the typed
        // text, so it is no bare prompt and _atPrompt simply stays set.
        if (!_marksPrompts && !_atPrompt && Dialect.ReadPrompt(cursorRow) is { IsBare: true } prompt)
            OnPromptReturned(shellsOwn: prompt.ShowsFolder);
    }

    /// <summary>Follows a shell that marks its prompt cycle (OSC 133): a prompt has returned once typing starts after it (B), a
    /// command runs once its output starts (C), and one that ended said how (D).</summary>
    private void OnShellMarked(ShellMark mark)
    {
        _marksPrompts = true;
        switch (mark.Kind)
        {
            case ShellMarkKind.PromptStart:
                _promptStart = mark;
                break;
            case ShellMarkKind.InputStart:
                _inputStart = mark;
                if (!_atPrompt) OnPromptReturned(shellsOwn: true);
                break;
            case ShellMarkKind.OutputStart:
                _atPrompt    = false;
                IsBusy       = true;
                LastExitCode = null;
                break;
            case ShellMarkKind.CommandEnd:
                LastExitCode = mark.ExitCode;
                break;
        }
    }

    /// <summary>The shell is back at a prompt: the command that ran has finished.</summary>
    private void OnPromptReturned(bool shellsOwn)
    {
        _atPrompt = true;
        IsBusy    = false;
        _captureSettled?.TrySetResult(true);   // a capture in flight: the command finished at a clean prompt
        PromptReturned?.Invoke(shellsOwn);
    }

    private void OnTransportFailed(string message)
        => _ = _onUi(() =>
        {
            if (_disposed) return;
            Display.Note($"[PTY] {message}", FailureStyle);
            IsBusy = false;
        });

    private void OnTransportExited(int exitCode)
        => _ = _onUi(() =>
        {
            if (_disposed) return;
            IsRunning = false;
            IsBusy    = false;
        });

    /// <summary>The pen the terminal's own notes of a failure are written in: the palette's red, which every theme draws.</summary>
    public static readonly TerminalStyle FailureStyle = new(TerminalColor.Palette(1), TerminalColor.Default, TerminalAttributes.None);

    // ── Closing ───────────────────────────────────────────────────────────

    public void Dispose()
    {
        ITerminalTransport? transport;
        lock (_transportGate)
        {
            if (_disposed) return;
            _disposed = true;
            transport  = _transport;
            _transport = null;
            _pendingInput.Clear();
        }
        _closing.Cancel();
        _closing.Dispose();
        _quietTimer?.Dispose();
        _captureSettled?.TrySetCanceled();
        if (transport is null) return;
        transport.Output -= OnTransportOutput;
        transport.Failed -= OnTransportFailed;
        transport.Exited -= OnTransportExited;
        transport.Dispose();
    }
}
