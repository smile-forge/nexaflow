using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Localization;
using Nexaflow.Terminal;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Terminal;

namespace Nexaflow.Features.Wsl.ViewModels;

/// <summary>
/// The WSL shell page: a distro's own shell — bash, zsh or whatever its user logs in with — drawn by the terminal surface, with the
/// distro's folder it is in above it, that folder's files and the distro's variables beside it, and the commands run in it on the other
/// side. Everything it shows is the distro's, named as Linux names it.
/// <para>
/// The shell itself is the <see cref="TerminalSession"/>'s, over the route to the distro's shell
/// (<see cref="TerminalShellRoute.ForLocationShell"/>): it starts it, feeds its output to the display the surface draws, and knows when the
/// prompt is back and where the shell is. What this adds is what the page shows of it and does with it — the panels, the variable editor,
/// the history, and the assistant's way into the shell (<see cref="TerminalCommandRunner"/>). It is the surface's
/// <see cref="ITerminalInput"/>: what is typed in the terminal comes here, and goes to the shell.
/// </para>
/// </summary>
public sealed partial class WslShellViewModel : ObservableObject, IPageViewModel, IDisposable, ITerminalInput
{
    private readonly IShellServices _shell;
    private readonly IAIService _ai;
    private readonly TerminalSession _session;
    private readonly TerminalCommandRunner _runner;
    private readonly CancellationTokenSource _closing = new();

    // How long the assistant's run_command waits before it asks what a command that has not returned is, and at most.
    private static readonly TimeSpan FirstRunCheck = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LongestRunCheck = TimeSpan.FromSeconds(30);

    // Cursor into the history while Up/Down step through it in the AI bar (-1 = not stepping).
    private int _historyCursor = -1;

    private bool _disposed;

    /// <param name="route">The distro's shell, started in the folder the page was opened on.</param>
    /// <param name="config">When a command that ends out of sight is told about.</param>
    /// <param name="syncs">The workspace's folder syncs, of which this page holds its distro's while it is open.</param>
    internal WslShellViewModel(TerminalShellRoute route, IShellServices shell, IAIService ai, WslConfig config, FolderSyncs syncs)
    {
        _shell = shell;
        _ai     = ai;
        _config = config;
        _syncs  = syncs;

        DistroName  = DistroNaming.Of(route.Files, route.StartFolder);
        _distroRoot = DistroNaming.RootOf(route.Files, route.StartFolder);

        _session = new TerminalSession(route, action => shell.RunOnUiAsync(action));
        _session.PropertyChanged += OnSessionChanged;
        _session.FolderMoved     += _ => { RefreshFiles(); SyncTabMeta(); };
        _session.PromptReturned  += OnPromptReturned;
        _session.CommandRan      += RecordHistory;
        _session.CommandRan      += OnCommandBegan;
        _session.Ready           += AdoptShellEnvironment;
        _session.OutputArrived   += OnOutputArrived;
        _completions = new ShellCompletions();

        _runner    = new TerminalCommandRunner(_session, JudgeRunAsync, () => FirstRunCheck, () => LongestRunCheck);
        _variables = new ShellVariables(route);

        _shell.Clipboard.KindsChanged += OnClipboardKindsChanged;

        BackgroundRuns.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasBackgroundRuns));
        _syncs.Changed += OnSyncRulesChanged;
        HoldSyncs();

        ShellStarted = _session.Start(null);
        RefreshFiles();
    }

    /// <summary>Set by the page registration so the page can keep the folder its tab reopens at, and know when it is looked at.</summary>
    public Page? Tab
    {
        get => _tab;
        set
        {
            if (_tab is not null) _tab.PropertyChanged -= OnTabChanged;
            _tab = value;
            if (value is null) return;
            value.PropertyChanged += OnTabChanged;
            if (value.IsActive) LastShown = DateTime.UtcNow;
        }
    }

    private Page? _tab;

    /// <summary>When the page was last brought into view — which shell, of several, a copy from the file browser goes into.</summary>
    internal DateTime LastShown { get; private set; }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
    if (e.PropertyName != nameof(Page.IsActive) || _tab is not { } tab) return;
    if (tab.IsActive) LastShown = DateTime.UtcNow;
    ReconcileRemote();
    }

    /// <summary>The distro the shell runs in, as This PC names it.</summary>
    public string DistroName { get; }

    /// <summary>What the terminal shows: drawn by the surface.</summary>
    public TerminalDisplay Display => _session.Display;

    /// <summary>The terminal's zoom: Ctrl+wheel, the chip, the shell's text size.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>The shell's start — awaited by tests; done once the shell is there, or failed.</summary>
    public Task ShellStarted { get; }

    /// <summary>The shell's programs being listed, once it has started — awaited by tests.</summary>
    public Task ShellCommandsListed => _session.CommandsListed;

    /// <summary>The shell's folder as the file system names it: where it started, then where the distro says it is.</summary>
    public string CurrentPath => _session.CurrentFolder;

    /// <summary>The shell's folder in the top bar, as Linux names it (<c>/home/adam</c>).</summary>
    public string ShownPath => _session.Dialect.ShowPath(CurrentPath);

    /// <summary>True while the most recently sent command is still running.</summary>
    public bool IsBusy => _session.IsBusy;

    /// <summary>Most-recent-first: the commands run here, each once.</summary>
    public ObservableCollection<string> CommandHistory { get; } = [];

    /// <summary>Whether nothing has been run here yet — the history panel says so.</summary>
    public bool HasNoHistory => CommandHistory.Count == 0;

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TerminalSession.IsBusy):
                OnPropertyChanged(nameof(IsBusy));
                break;
            case nameof(TerminalSession.CurrentFolder):
                OnPropertyChanged(nameof(CurrentPath));
                OnPropertyChanged(nameof(ShownPath));
                break;
        }
    }

    // ── What the person types (ITerminalInput) ────────────────────────────

    /// <summary>Text typed or pasted, as typed — except a paste that is one path of this PC alone, as Explorer's address bar copies it, which
    /// is given as the distro names it. A real character (not a lone space) takes over from a command the assistant is watching.</summary>
    public void Type(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!string.IsNullOrWhiteSpace(text)) _runner.StopWatch();
        _session.Send(PastedPathAsLinux(text) ?? text);
    }

    /// <summary>
    /// <paramref name="text"/>, when it is a paste of one path of this PC and nothing else, as the distro reaches that path — a distro's own
    /// folder by its Linux path, a drive's under where the distro mounts it — quoted as the shell reads it, and bracketed as the paste was.
    /// Null for anything else, which is typed as it came.
    /// </summary>
    private string? PastedPathAsLinux(string text)
    {
        const string Open = "\x1b[200~", Close = "\x1b[201~";
        bool bracketed = text.StartsWith(Open, StringComparison.Ordinal) && text.EndsWith(Close, StringComparison.Ordinal);
        var path = (bracketed ? text[Open.Length..^Close.Length] : text).Trim().Trim('"');
        if (path.Length < 3 || path.AsSpan().ContainsAny('\r', '\n') || !Path.IsPathFullyQualified(path)) return null;

        var linux = _session.Route.Files.TryToVirtual(path) is { } inDistro && inDistro.StartsWith(_distroRoot, StringComparison.OrdinalIgnoreCase)
            ? _session.Dialect.FormatPathWord(path)   // the dialect names a Windows path as its shell does; never a path already turned
            : _drives.ToLinux(path) is { } mounted ? PosixShellDialect.ExactWord(mounted) : null;
        return linux is null ? null : bracketed ? Open + linux + Close : linux;
    }

    /// <summary>Where the distro mounts this PC's drives, learnt once the shell is there.</summary>
    private readonly WindowsDrives _drives = new();

    /// <summary>A special key, as a terminal sends it — real interaction, so it takes over from a watched command. While suggestions are
    /// up, the keys that choose among them are theirs.</summary>
    public void Press(string sequence)
    {
        if (string.IsNullOrEmpty(sequence) || HandleCompletionKey(sequence)) return;
        _runner.StopWatch();
        _session.Send(sequence);
    }

    /// <summary>Enter: at a prompt the line runs, as typed, and history keeps it; while a program runs it is forwarded, kept nowhere.</summary>
    public void Enter()
    {
        HideCompletions();
        _session.Enter();
    }

    /// <summary>Ctrl+Break: ends the foreground command's process tree, keeping the shell.</summary>
    public void TerminateForeground()
    {
        _runner.StopWatch();
        _session.TerminateForeground();
    }

    /// <summary>The surface has settled on this many cells: the shell is told.</summary>
    public void Resize(int columns, int rows) => _session.Resize(columns, rows);

    /// <summary>Interrupts the running program (the transport's Ctrl+C), clearing the busy mark.</summary>
    public void SendCtrlC()
    {
        _runner.StopWatch();
        _session.Interrupt();
    }

    // ── Running commands ──────────────────────────────────────────────────

    /// <summary>
    /// Runs <paramref name="command"/> in the shell as written — never joined onto what was half-typed at the prompt — and keeps it in
    /// history. Used by the AI bar, the assistant, a history re-run, a variable's export and a folder double-clicked; the person types into
    /// the terminal instead.
    /// </summary>
    public void SendCommand(string command) => _session.SendCommand(command);

    /// <summary>Re-runs a history entry.</summary>
    [RelayCommand]
    private void Rerun(string? command)
    {
        if (!string.IsNullOrWhiteSpace(command)) SendCommand(command);
    }

    private void RecordHistory(string command)
    {
        CommandHistory.Remove(command);
        CommandHistory.Insert(0, command);
        _historyCursor = -1;
        OnPropertyChanged(nameof(HasNoHistory));
    }

    /// <summary>What a line typed in the AI bar is, for the distro's shell — a command to run, a request for the assistant, or unclear.</summary>
    public ConsoleLineVerdict JudgeLine(string input) => _session.JudgeLine(input);

    /// <summary>
    /// AI-bar keys while a <c>&gt;</c> command targets this shell: Up and Down step through the history. Not handled otherwise, so the
    /// bar's own handling runs.
    /// </summary>
    public ChatKeyResult HandleChatKey(ConsoleKey key, KeyModifiers modifiers, string text, int caretIndex)
    {
        if (modifiers != KeyModifiers.None) return ChatKeyResult.NotHandled;

        // An empty bar counts — the shell is the active page, so Up behaves as a terminal's — and so does one already in command mode;
        // a plain message is left alone so Up and Down still move its caret.
        if (text.Length != 0 && !text.StartsWith('>')) return ChatKeyResult.NotHandled;

        return key switch
        {
            ConsoleKey.UpArrow   => HistoryStep(+1),
            ConsoleKey.DownArrow => HistoryStep(-1),
            _                    => ChatKeyResult.NotHandled,
        };
    }

    private ChatKeyResult HistoryStep(int delta)
    {
        if (CommandHistory.Count == 0) return ChatKeyResult.NotHandled;

        _historyCursor = Math.Clamp(_historyCursor + delta, -1, CommandHistory.Count - 1);

        // Most-recent-first: Up walks to older ones; Down back to an empty '>'.
        var newText = _historyCursor < 0 ? ">" : ">" + CommandHistory[_historyCursor];
        return new ChatKeyResult(true, newText, newText.Length);
    }

    // ── Prompts and the tab ───────────────────────────────────────────────

    /// <summary>The shell is back at a prompt: the command that ran has ended. At its own prompt the variables catch up and the tab
    /// follows.</summary>
    private void OnPromptReturned(bool shellsOwn)
    {
        OnCommandEnded();
        if (!shellsOwn) return;
        RefreshEnvVars(atPrompt: true);
        SyncTabMeta();
    }

    /// <summary>Keeps the folder the tab reopens at with the shell.</summary>
    private void SyncTabMeta()
    {
        if (Tab is null || string.IsNullOrEmpty(CurrentPath)) return;
        Tab.PageParams = new Dictionary<string, string> { ["path"] = CurrentPath };
    }

    /// <summary>Shown again on a folder: the shell changes to it, or says it cannot reach it. Shown again where it is, nothing is sent.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.GetValueOrDefault("path") is not { Length: > 0 } folder
            || string.Equals(folder, CurrentPath, _session.Dialect.PathComparison)) return;

        if (_session.Dialect.FormatCdCommand(folder) is { } cd) SendCommand(cd);
        else _session.Note(Str.Format("Wsl.Terminal.Unreachable", folder), TerminalSession.FailureStyle);
    }

    // ── Files panel ───────────────────────────────────────────────────────

    /// <summary>The shell's folder for the Files panel, listed through the distro: files first — they are what is dragged onto the shell or
    /// the bar — then folders, each named as Linux names it.</summary>
    public ObservableCollection<TerminalFsEntry> Files { get; } = [];

    // Each listing of the folder, so one overtaken by a later move is not shown.
    private int _filesListing;

    private void RefreshFiles() => _ = ListFilesAsync(CurrentPath, ++_filesListing);

    private async Task ListFilesAsync(string folder, int listing)
    {
        IReadOnlyList<TerminalFsEntry> listed;
        try { listed = await TerminalFileList.ListAsync(_session.Route.Files, folder, _session.Dialect.ShowPath, _closing.Token); }
        catch (OperationCanceledException) { return; }

        await _shell.RunOnUiAsync(() =>
        {
            if (listing != _filesListing || _disposed) return;
            Files.Clear();
            foreach (var entry in listed) Files.Add(entry);
        });
    }

    /// <summary>A folder of the Files panel, opened: the shell changes to it. A file is there to be dragged, not run.</summary>
    [RelayCommand]
    public void NavigateInto(TerminalFsEntry? entry)
    {
        if (entry is { IsDirectory: true } && _session.Dialect.FormatCdCommand(entry.FullPath) is { } cd) SendCommand(cd);
    }

    /// <summary>A file of the Files panel as another program opens it — its <c>\\wsl.localhost</c> path — dragged out of the panel.</summary>
    public string WindowsPathOf(TerminalFsEntry entry) => _session.Route.Files.TryResolveReal(entry.FullPath) ?? entry.FullPath;

    /// <summary>Files dropped on the shell or its AI bar, as the Linux paths that name them, single-quoted; null when none can be.</summary>
    public string? FormatDroppedPaths(IDragPayload payload) => TerminalDropLogic.BuildInsertText(payload, _session.Dialect.FormatPathWord);

    // ── Closing ───────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _runner.StopWatch();
        HideCompletions();
        _completionDelay?.Dispose();
        _session.OutputArrived -= OnOutputArrived;
        _closing.Cancel();
        _closing.Dispose();
        _shell.Clipboard.KindsChanged -= OnClipboardKindsChanged;
        LetGoOfSyncs();
        ReconcileRemote();
        _remoteClock?.Dispose();
        ShownRun = null;
        Tab = null;
        _session.PropertyChanged -= OnSessionChanged;
        _session.Dispose();
    }
}
