using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Console.Models;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Localization;
using Nexaflow.Terminal;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Nexaflow.Visuals.Avalonia.Terminal;

namespace Nexaflow.Features.Console.ViewModels;

/// <summary>
/// The Console page: the Windows command prompt — cmd.exe on this computer, in ConPTY — drawn by the terminal surface, with the folder it
/// is in above it, its files and its variables beside it and the commands run in it on the other side.
/// <para>
/// The shell itself is the <see cref="TerminalSession"/>'s: it starts it, feeds its output to the display the surface draws, and knows
/// when the prompt is back and where the shell is. What this adds is what the page shows of it and does with it — the panels, the
/// environment the console was opened with and its start-up command, the overlays that edit a variable and pick an environment, the
/// history, and the assistant's way into the shell (<see cref="TerminalCommandRunner"/>). It is the surface's
/// <see cref="ITerminalInput"/>: what is typed in the console comes here, and goes to the shell.
/// </para>
/// </summary>
public sealed partial class ConsoleViewModel : ObservableObject, IPageViewModel, IDisposable, ITerminalInput
{
    private readonly ConsoleConfig _config;
    private readonly IVirtualFileSystem _files;
    private readonly IShellServices _shell;
    private readonly IAIService _ai;
    private readonly TerminalSession _session;
    private readonly TerminalCommandRunner _runner;
    private readonly CancellationTokenSource _closing = new();

    /// <summary>The environment the console runs in: its tab title, start-up command and variables.</summary>
    private TerminalEnvironment? _activeEnv;

    // The start-up command waits for the shell's first prompt: 0 = waiting for it, 1 = a cd was sent and its prompt is awaited, 2 = done.
    private int _initPhase;
    private string? _pendingInitCmd;

    // Cursor into the history while Up/Down step through it in the AI bar (-1 = not stepping).
    private int _historyCursor = -1;

    private bool _disposed;

    /// <param name="config">The console's environments and the folders that remember one.</param>
    /// <param name="route">The shell: cmd on this computer, started where the console was opened.</param>
    /// <param name="files">The file system the folders are named in.</param>
    /// <param name="initialEnv">The environment it opens in; null with <paramref name="pickerPending"/> while the picker asks.</param>
    /// <param name="pickerPending">The launch picker will ask which environment: the shell starts with none, and takes the pick live.</param>
    internal ConsoleViewModel(ConsoleConfig config, TerminalShellRoute route, IVirtualFileSystem files, IShellServices shell, IAIService ai,
                              TerminalEnvironment? initialEnv, bool pickerPending = false)
    {
        _config = config;
        _files  = files;
        _shell  = shell;
        _ai     = ai;

        _session = new TerminalSession(route, action => shell.RunOnUiAsync(action));
        _session.PropertyChanged += OnSessionChanged;
        _session.FolderMoved     += _ => { RefreshFiles(); SyncTabMeta(); };
        _session.PromptReturned  += OnPromptReturned;
        _session.CommandRan      += RecordHistory;
        _session.Ready           += AdoptShellEnvironment;

        _runner = new TerminalCommandRunner(_session, JudgeRunAsync,
                                            () => TimeSpan.FromSeconds(Math.Max(1, _config.WatcherInitialSeconds)),
                                            () => TimeSpan.FromSeconds(Math.Max(_config.WatcherInitialSeconds, _config.WatcherMaxSeconds)));
        _variables = new ShellVariables(route);

        // When the launch picker is to ask, the shell starts with no environment and takes the pick live; otherwise the environment's
        // variables are laid over the shell as it starts, and only its start-up command waits for the first prompt.
        _activeEnv      = pickerPending ? null : initialEnv ?? _config.Environments.FirstOrDefault();
        _pendingInitCmd = _activeEnv?.InitialCommand;
        _initPhase      = _pendingInitCmd is not null ? 0 : 2;

        ShellStarted = _session.Start(_activeEnv?.EnvOverrides);
        RefreshFiles();
    }

    /// <summary>Set by the page registration so the console can keep its own page's title and the folder it reopens at.</summary>
    public Page? Tab { get; set; }

    /// <summary>What the terminal shows: drawn by the surface.</summary>
    public TerminalDisplay Display => _session.Display;

    /// <summary>The console's zoom: Ctrl+wheel, the chip, the shell's text size.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>The shell's start — awaited by tests; done once the shell is there, or failed.</summary>
    public Task ShellStarted { get; }

    /// <summary>The shell's programs being listed, once it has started — awaited by tests.</summary>
    public Task ShellCommandsListed => _session.CommandsListed;

    /// <summary>The shell's folder as the file system names it: where it started, then where its host says it is.</summary>
    public string CurrentPath => _session.CurrentFolder;

    /// <summary>The shell's folder in the top bar, as the shell names it.</summary>
    public string ShownPath => _session.Dialect.ShowPath(CurrentPath);

    /// <summary>True while the most recently sent command is still running.</summary>
    public bool IsBusy => _session.IsBusy;

    /// <summary>Whether the top-bar Configure button is shown: the console's environments have a section to open.</summary>
    public bool ShowConfigureButton => !string.IsNullOrEmpty(_config.ConfigName);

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

    /// <summary>Opens the workspace Configure overlay on the console's environments.</summary>
    [RelayCommand]
    private void Configure() => _shell.OpenWorkspaceConfig(_config.ConfigName);

    // ── What the person types (ITerminalInput) ────────────────────────────

    /// <summary>Text typed or pasted, as typed. A real character (not a lone space) takes over from a command the assistant is
    /// watching.</summary>
    public void Type(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (!string.IsNullOrWhiteSpace(text)) _runner.StopWatch();
        _session.Send(text);
    }

    /// <summary>A special key, as a terminal sends it — real interaction, so it takes over from a watched command.</summary>
    public void Press(string sequence)
    {
        if (string.IsNullOrEmpty(sequence)) return;
        _runner.StopWatch();
        _session.Send(sequence);
    }

    /// <summary>Enter: at a prompt the line runs and history keeps it; while a program runs it is forwarded, kept nowhere. A lone Enter
    /// does not take over from a watched command.</summary>
    public void Enter() => _session.Enter();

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
    /// history. Used by the start-up command, the AI bar, the assistant, a history re-run, an environment's variables and a folder
    /// double-clicked; the person types into the terminal instead.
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

    /// <summary>What a line typed in the AI bar is, for cmd — a command to run, a request for the assistant, or unclear.</summary>
    public ConsoleLineVerdict JudgeConsoleLine(string input) => _session.JudgeLine(input);

    /// <summary>
    /// AI-bar keys while a <c>&gt;</c> command targets this console: Up and Down step through the history. Not handled otherwise, so the
    /// bar's own handling runs.
    /// </summary>
    public ChatKeyResult HandleChatKey(ConsoleKey key, KeyModifiers modifiers, string text, int caretIndex)
    {
        if (modifiers != KeyModifiers.None) return ChatKeyResult.NotHandled;

        // An empty bar counts — the console is the active page, so Up behaves as a terminal's — and so does one already in console mode;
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

    // ── Prompts and the start-up command ──────────────────────────────────

    /// <summary>The shell is back at a prompt. At its own — not a bare <c>&gt;</c> another program printed — the panels catch up, the
    /// start-up command moves on and the tab follows.</summary>
    private void OnPromptReturned(bool shellsOwn)
    {
        if (!shellsOwn) return;
        RefreshEnvVars(atPrompt: true);
        if (_initPhase != 2)
        {
            _initPhase = 2;
            if (_pendingInitCmd is { } command)
            {
                _pendingInitCmd = null;
                SendCommand(command);
            }
        }
        SyncTabMeta();
    }

    /// <summary>Keeps the tab's title — the environment's, where it names one — and the folder it reopens at, with the shell.</summary>
    private void SyncTabMeta()
    {
        if (Tab is null) return;

        if (_activeEnv?.TabTitle is { Length: > 0 } title)
        {
            Tab.Title = title;
            Tab.Breadcrumbs.Clear();
            Tab.Breadcrumbs.Add(new BreadcrumbSegment { Label = title });
        }

        if (!string.IsNullOrEmpty(CurrentPath))
            Tab.PageParams = new Dictionary<string, string> { ["path"] = CurrentPath };
    }

    /// <summary>Re-applies a folder and an environment when the open tab is asked for again with them.</summary>
    public void ApplyParams(string? newPath, string? envName)
    {
        if (envName is not null && _config.FindEnvByName(envName) is { } env && env != _activeEnv)
        {
            _activeEnv      = env;
            _pendingInitCmd = env.InitialCommand;
            SyncTabMeta();
        }

        // Only a move when the shell is not already there, so a tab merely shown again sends nothing.
        if (newPath is not null && !string.Equals(newPath, CurrentPath, _session.Dialect.PathComparison))
        {
            if (_session.Dialect.FormatCdCommand(newPath) is { } cd)
            {
                _initPhase = _pendingInitCmd is not null ? 1 : 2;
                SendCommand(cd);
            }
            else _session.Note(Str.Format("Console.Terminal.Unreachable", newPath), TerminalSession.FailureStyle);
        }
        else if (_pendingInitCmd is { } command && !IsBusy)
        {
            _pendingInitCmd = null;
            SendCommand(command);
        }
    }

    /// <summary>Shown again: moves to the folder or environment the re-open names.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        var newPath = pageParams.GetValueOrDefault("path");
        var envName = pageParams.GetValueOrDefault("env");
        if (newPath is not null || envName is not null) ApplyParams(newPath, envName);
    }

    // ── Files panel ───────────────────────────────────────────────────────

    /// <summary>The shell's folder for the Files panel: files first — they are what is dragged onto the console or the bar — then folders.</summary>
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

    /// <summary>A file of the Files panel as another program opens it — where Windows reaches it — dragged out of the panel.</summary>
    public string WindowsPathOf(TerminalFsEntry entry) => _session.Route.Files.TryResolveReal(entry.FullPath) ?? entry.FullPath;

    /// <summary>Files dropped on the console or its AI bar, as the words of a cmd line that name them; null when none can be.</summary>
    public string? FormatDroppedPaths(IDragPayload payload) => TerminalDropLogic.BuildInsertText(payload, _session.Dialect.FormatPathWord);

    // ── Closing ───────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _runner.StopWatch();
        _closing.Cancel();
        _closing.Dispose();
        _session.PropertyChanged -= OnSessionChanged;
        _session.Dispose();
    }
}
