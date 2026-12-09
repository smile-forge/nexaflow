using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.Models;

/// <summary>Where a command run in the background stands.</summary>
public enum BackgroundRunState
{
    Running,
    Succeeded,
    Failed,
    Stopped,
}

/// <summary>
/// A command run in the distro with no terminal — <c>sh -c</c>, in the shell's folder, on the distro's login <c>PATH</c> — as a job of the
/// workspace's: it runs on while the person works elsewhere, or closes the shell, says its latest line on its row of the background tasks,
/// and tells the person when it ends, how, and after how long. What it printed is kept — its last lines, up to a bound — for the page to
/// show. Raised on the UI thread: what the program writes is gathered off it and shown a turn at a time, however fast it comes.
/// </summary>
public sealed partial class BackgroundRun : ObservableObject, IWorkspaceJob
{
    /// <summary>The most lines of output kept: the end of a long build's output is what matters.</summary>
    internal const int KeptLines = 5000;

    private readonly IShellServices _shell;
    private readonly IProgramHost _host;
    private readonly string _folder;
    private readonly string _distro;
    private readonly Page? _tab;
    private readonly Func<DateTime> _clock;
    private readonly CancellationTokenSource _stopHere = new();

    private readonly Lock _gate = new();
    private readonly Queue<string> _lines = new();
    private string _latest = string.Empty;
    private int _showPending;

    /// <param name="host">The distro, running programs.</param>
    /// <param name="command">The command line, as a shell reads it.</param>
    /// <param name="folder">Where it runs, as the file system names it.</param>
    /// <param name="distro">The distro's name, for what the person is told.</param>
    /// <param name="tab">The shell page it was started from, which the notice of its end opens; null for none.</param>
    internal BackgroundRun(IShellServices shell, IProgramHost host, string command, string folder, string distro, Page? tab,
                           Func<DateTime>? clock = null)
    {
        _shell   = shell;
        _host    = host;
        _folder  = folder;
        _distro  = distro;
        _tab     = tab;
        _clock   = clock ?? (() => DateTime.UtcNow);
        Command  = command;
        Began    = _clock();
    }

    /// <summary>The command line it runs.</summary>
    public string Command { get; }

    /// <summary>When it began.</summary>
    public DateTime Began { get; }

    /// <summary>"Running make in Ubuntu".</summary>
    public string Description => Str.Format("Wsl.Run.DescriptionFormat", Command, _distro);

    /// <summary>Where it stands.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(Glyph))]
    private BackgroundRunState _state = BackgroundRunState.Running;

    /// <summary>Whether it is still running — what Stop is offered for.</summary>
    public bool IsRunning => State == BackgroundRunState.Running;

    /// <summary>Its state, at a glance.</summary>
    public string Glyph => State switch
    {
        BackgroundRunState.Running   => "⏳",
        BackgroundRunState.Succeeded => "✓",
        BackgroundRunState.Failed    => "✗",
        _                            => "■",
    };

    /// <summary>The last line it printed.</summary>
    [ObservableProperty] private string _lastLine = string.Empty;

    /// <summary>What it ended with; null while it runs, or when stopped.</summary>
    [ObservableProperty] private int? _exitCode;

    /// <summary>How long it ran, once it ended.</summary>
    [ObservableProperty] private string _took = string.Empty;

    /// <summary>What it printed, its last <see cref="KeptLines"/> lines, stdout and stderr as they came.</summary>
    public string ReadOutput()
    {
        lock (_gate) return string.Join("\n", _lines);
    }

    /// <summary>Ends it here — from its page, where the person sees it — keeping what it printed.</summary>
    public void Stop() => _stopHere.Cancel();

    public async Task RunAsync(IJobRun run, CancellationToken stop)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, _stopHere.Token);
        ProgramExit exit;
        try
        {
            exit = await _host.RunProgramAsync(new ProgramRun("sh", ["-c", Command], _folder), new LineSink(this, run), either.Token);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            await EndAsync(BackgroundRunState.Stopped, null);   // stopped from its page: it ends quietly, as asked
            return;
        }
        catch (OperationCanceledException)
        {
            await EndAsync(BackgroundRunState.Stopped, null);
            throw;
        }
        catch (Exception failed) when (failed is LocationException or ArgumentException)
        {
            Heard(failed.Message);
            await EndAsync(BackgroundRunState.Failed, null);
            throw;
        }

        await EndAsync(exit.Succeeded ? BackgroundRunState.Succeeded : BackgroundRunState.Failed, exit.ExitCode);

        var took = Elapsed();
        var said = exit.Succeeded
            ? Str.Format("Wsl.Command.SucceededFormat", Command, _distro, took)
            : Str.Format("Wsl.Command.FailedFormat", Command, _distro, exit.ExitCode, took);
        if (_tab is { } tab) _shell.ShowNotification(said, tab);
        else _shell.ShowNotification(said);
    }

    private string Elapsed() => TerminalAssistantText.DescribeElapsed(_clock() - Began);

    private Task EndAsync(BackgroundRunState state, int? exitCode)
    {
        var took = Elapsed();
        return _shell.RunOnUiAsync(() =>
        {
            ShowLatest();
            ExitCode = exitCode;
            Took     = took;
            State    = state;
        });
    }

    /// <summary>A line it printed: kept, and shown on its page at the UI thread's next turn.</summary>
    private void Heard(string line)
    {
        lock (_gate)
        {
            _lines.Enqueue(line);
            _latest = line;
            if (_lines.Count > KeptLines) _lines.Dequeue();
        }
        if (Interlocked.Exchange(ref _showPending, 1) == 0) _ = _shell.RunOnUiAsync(ShowLatest);
    }

    private void ShowLatest()
    {
        Volatile.Write(ref _showPending, 0);
        string latest;
        lock (_gate) latest = _latest;
        LastLine = latest;
    }

    /// <summary>Each line it writes: kept, and its row of the background tasks told.</summary>
    private sealed class LineSink(BackgroundRun owner, IJobRun run) : IProgress<string>
    {
        public void Report(string value)
        {
            owner.Heard(value);
            run.Tell(value);
        }
    }
}
