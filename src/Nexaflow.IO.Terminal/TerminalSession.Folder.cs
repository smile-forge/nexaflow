namespace Nexaflow.IO.Terminal;

// ── Where the shell is ────────────────────────────────────────────────────
//
// A prompt the dialect reads off the cursor row says when one returns; a shell that marks its prompts (OSC 133) needs no reading.
// Neither says where the shell is: printed text can imitate both, so the folder is only ever asked of the shell's host.
public sealed partial class TerminalSession
{
    // How often the host is asked while output pours, how often while none comes, and how long one answer is waited for.
    private static readonly TimeSpan FolderPace      = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan FolderHeartbeat = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FolderPatience  = TimeSpan.FromSeconds(5);

    private volatile bool _folderStale;
    private long _folderAskedAt = -(long)FolderPace.TotalMilliseconds;
    private Task _followingFolder = Task.CompletedTask;
    private string _currentFolder;

    /// <summary>
    /// The shell's folder as the file system names it: where it started, then where its host says it is. It is what the assistant may
    /// be granted and what a tab reopens at, so nothing printed ever sets it.
    /// </summary>
    public string CurrentFolder
    {
        get => _currentFolder;
        private set => SetProperty(ref _currentFolder, value);
    }

    /// <summary>The shell moved to another folder (<see cref="CurrentFolder"/>) — by the shell's own path comparison, not a change of case
    /// alone.</summary>
    public event Action<string>? FolderMoved;

    /// <summary>The shell is in <paramref name="folder"/>; <see cref="FolderMoved"/> is raised only when that is a move.</summary>
    private void MoveTo(string folder)
    {
        if (_disposed) return;
        bool moved = !string.Equals(folder, CurrentFolder, Dialect.PathComparison);
        CurrentFolder = folder;
        if (moved) FolderMoved?.Invoke(folder);
    }

    /// <summary>
    /// Has the host asked where the shell is. Any output is the cue, whatever it holds — a shell prints once it is back at its prompt, so
    /// the last answer is the true one, and nothing printed can name a folder. Printed text can stop the prompt being printed (an escape
    /// left open swallows what follows it), so the host is asked on a heartbeat too (<see cref="KeepFollowingFolderAsync"/>). Called on
    /// the UI thread; asks share one loop.
    /// </summary>
    private void FollowFolder()
    {
        _folderStale = true;
        if (_followingFolder.IsCompleted) _followingFolder = FollowFolderAsync();
    }

    private async Task FollowFolderAsync()
    {
        while (_folderStale && !_disposed)
        {
            try
            {
                var early = (long)FolderPace.TotalMilliseconds - (Environment.TickCount64 - _folderAskedAt);
                if (early > 0) await Task.Delay(TimeSpan.FromMilliseconds(early), _closing.Token);

                _folderStale   = false;
                _folderAskedAt = Environment.TickCount64;
                if (CurrentTransport() is not { } transport) return;

                using var patience = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
                patience.CancelAfter(FolderPatience);
                if (await transport.GetWorkingDirectoryAsync(patience.Token) is { } named && Dialect.ToFolder(named) is { } folder)
                    await _onUi(() => MoveTo(folder));
            }
            catch (OperationCanceledException)
            {
                // closed, or no answer in time: the last folder the host named stands
            }
            catch (ObjectDisposedException)
            {
                return;   // closed while asking
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceWarning($"The shell's folder could not be read: {e.Message}");
            }
        }
    }

    /// <summary>Asks the host where the shell is every <see cref="FolderHeartbeat"/>, so a move the shell printed nothing after is
    /// followed too, until the terminal closes.</summary>
    private async Task KeepFollowingFolderAsync(CancellationToken ct)
    {
        try
        {
            using var beat = new PeriodicTimer(FolderHeartbeat);
            while (await beat.WaitForNextTickAsync(ct)) await _onUi(FollowFolder);
        }
        catch (OperationCanceledException) { /* closed */ }
    }

    /// <summary>Waits for the folder the output so far asked for, so what follows a <c>cd</c> is judged by where it went.</summary>
    private async Task FolderSettledAsync(CancellationToken ct)
    {
        var following = Task.CompletedTask;
        await _onUi(() => { following = _followingFolder; });
        try { await following.WaitAsync(FolderPatience, ct); }
        catch (Exception unsettled) when (unsettled is TimeoutException or OperationCanceledException)
        {
            // the last folder the host named stands
        }
    }

    /// <summary>
    /// Moves the shell to <paramref name="folder"/>, in its own words, unless it is there already; false when the shell cannot reach it —
    /// then nothing is sent, and the caller says so.
    /// </summary>
    public bool GoTo(string folder)
    {
        if (string.Equals(folder, CurrentFolder, Dialect.PathComparison)) return true;
        if (Dialect.FormatCdCommand(folder) is not { } cd) return false;
        SendCommand(cd);
        return true;
    }
}
