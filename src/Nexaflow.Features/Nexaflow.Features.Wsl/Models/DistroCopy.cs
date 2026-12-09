using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Wsl.Models;

/// <summary>
/// Files copied between this PC and a WSL distro — either way, through the runtime's file system, which writes a distro's files through
/// the distro so they keep Linux's permissions — as a job of the workspace's: it carries on wherever the person goes, says how far it has
/// come on its row of the background tasks and can be stopped there, and once it is done the person is told, with a way back to the shell
/// it was started from. A name already in the folder is kept, the copy taking a free one beside it.
/// </summary>
internal sealed class DistroCopy : IWorkspaceJob
{
    private readonly IShellServices _shell;
    private readonly IVirtualFileSystem _files;
    private readonly IReadOnlyList<string> _sources;
    private readonly string _destination;
    private readonly string _shownDestination;
    private readonly Page? _tab;
    private readonly Action? _landed;
    private readonly string _what;

    /// <param name="sources">What is copied: files and folders, by the paths the file system names them by.</param>
    /// <param name="destination">The folder they are copied into, as the file system names it.</param>
    /// <param name="shownDestination">That folder as the person knows it — <c>/home/adam</c> for a distro's.</param>
    /// <param name="tab">The shell page it was started from, which the notice of its end opens; null for none.</param>
    /// <param name="landed">Run once everything has been copied, off the UI thread.</param>
    public DistroCopy(IShellServices shell, IVirtualFileSystem files, IReadOnlyList<string> sources, string destination,
                      string shownDestination, Page? tab, Action? landed = null)
    {
        _shell            = shell;
        _files            = files;
        _sources          = sources;
        _destination      = destination;
        _shownDestination = shownDestination;
        _tab              = tab;
        _landed           = landed;
        _what             = sources.Count == 1 ? files.GetDisplayName(sources[0]) : Str.Format("Wsl.Copy.ItemsFormat", sources.Count);
        Description       = Str.Format("Wsl.Copy.IntoFormat", _what, shownDestination);
    }

    /// <summary>"Copying notes.txt to /home/adam".</summary>
    public string Description { get; }

    /// <summary>Where each source lands: under its own name in the destination folder.</summary>
    internal IReadOnlyList<TransferItem> Items
        => [.. _sources.Select(source => new TransferItem(source, _files.ChildPath(_destination, _files.GetDisplayName(source))))];

    public async Task RunAsync(IJobRun run, CancellationToken stop)
    {
        var scan    = await FileTransferEngine.ScanAsync(_sources, _files, stop);
        var request = new FileTransferRequest(TransferKind.Copy, Items) { FileSystem = _files };
        var result  = await FileTransferEngine.RunAsync(request, scan, new RowProgress(run), prompt: null, stop);

        stop.ThrowIfCancellationRequested();
        if (!result.Completed) throw new OperationCanceledException(stop);
        if (result.Failures is [var first, ..])
            throw new IOException(Str.Format("Wsl.Copy.FailedFormat", result.Failures.Count, _shownDestination, first.Message));

        _landed?.Invoke();
        var done = Str.Format("Wsl.Copy.DoneFormat", _what, _shownDestination);
        if (_tab is { } tab) _shell.ShowNotification(done, tab);
        else _shell.ShowNotification(done);
    }

    /// <summary>The run's progress, said on the job's row as it comes: how many of the files, and how much of the bytes.</summary>
    private sealed class RowProgress(IJobRun run) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value)
            => run.Tell(value.Phase == TransferPhase.Scanning
                ? null
                : Str.Format("Wsl.Copy.ProgressFormat", value.ItemsDone, value.ItemsTotal,
                             SizeFormatter.FormatBytes(value.BytesDone), SizeFormatter.FormatBytes(value.BytesTotal)));
    }
}
