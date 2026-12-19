using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Features.VirtualDisk.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;
using Nexaflow.FilePane;
using Nexaflow.Features.VirtualDisk.ClientTools;

namespace Nexaflow.Features.VirtualDisk.ViewModels;

/// <summary>
/// The "As Disk" inspector: disk/partition/volume metadata on the left, a <b>lazily-expanded</b> contents
/// tree in the middle, and an action bar (Extract-all, Mount). Everything it shows is read through
/// <see cref="DiskImageContents"/> — the metadata from the image's superblocks, the tree one directory at a
/// time as folders are opened — and no disk handle is held between operations, so switching away from and
/// back to the tab leaks nothing.
/// </summary>
public sealed partial class VirtualDiskViewModel : ObservableObject, IPageViewModel
{
    private readonly IShellServices _shell;
    private readonly DiskImageContents _contents;

    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _format = "…";
    [ObservableProperty] private string _capacityText = string.Empty;
    [ObservableProperty] private string _partitionScheme = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _isBusy;

    /// <summary>False until the initial superblock read finishes (success OR failure). Gates the AI send so
    /// the model is never handed the "unrecognised" fallback for a disk that is simply still loading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand))]
    private bool _isRecognised;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MountCommand))]
    private bool _canMount;

    /// <summary>Formatted volume rows for the metadata pane.</summary>
    public ObservableCollection<DiskVolumeRow> Volumes { get; } = [];

    /// <summary>The image's contents: a file pane rooted at the image, as an outline — each folder opens in place beneath itself, read
    /// through the runtime's file systems the first time it is opened and kept while it is shut — narrowed by a "?" search.</summary>
    public FilePaneModel Pane { get; }

    /// <summary>The image's facts as read — invariant values the AI tools report. The bound <c>Format</c>,
    /// <c>PartitionScheme</c> and <see cref="Volumes"/> are their labels in the person's language.</summary>
    private DiskInfo? _info;

    /// <summary>The initial-load task — awaited by tests; not part of the UI flow.</summary>
    internal Task WhenLoaded { get; }

    public VirtualDiskViewModel(string path, IShellServices shell, IVirtualFileSystem vfs)
    {
        _shell = shell;
        _contents = new DiskImageContents(vfs, path);
        _fileName = _contents.HasImage ? _contents.DisplayName : Str.Get("VirtualDisk.Info.UntitledImage");
        CanMount = _contents.HasImage && MountSupport.CanMount(_contents.ImagePath);
        Pane = shell.FileSystems.CreatePane();
        Pane.Layout = FilePaneLayout.Outline;
        Pane.Commands = new DiskEntryCommands();
        WhenLoaded = LoadAsync();
    }

    // ── Loading ──────────────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        // IsLoaded flips true on every exit path (incl. the early returns below), so the readiness gate
        // always releases and GetContext can tell "still loading" apart from "genuinely unreadable".
        try
        {
            if (!await _contents.IsImageFileAsync())
            {
                IsRecognised = false;
                Format = Str.Get("VirtualDisk.Info.NoFile");
                StatusText = Str.Get("VirtualDisk.Status.NoImage");
                return;
            }

            DiskInfo? info = null;
            string? error = null;
            await RunBusyAsync(Str.Get("VirtualDisk.Status.ReadingDisk"), async () =>
            {
                try { info = await _contents.DescribeAsync(); }
                catch (Exception ex) { error = ex.Message; }
            });

            if (info is null || info.Volumes.Count == 0)
            {
                IsRecognised = false;
                Format = info is null ? Str.Get("VirtualDisk.Info.Unrecognised") : FormatLabel(info.Format);
                StatusText = error is null
                    ? Str.Get("VirtualDisk.Status.NoFileSystem")
                    : Str.Format("VirtualDisk.Status.ReadFailedFormat", error);
                return;
            }

            _info = info;
            IsRecognised = true;
            Format = FormatLabel(info.Format);
            CapacityText = info.Capacity > 0 ? SizeFormatter.FormatBytes(info.Capacity) : "—";
            PartitionScheme = PartitionSchemeLabel(info.PartitionScheme);
            Volumes.Clear();
            foreach (var v in info.Volumes) Volumes.Add(DiskVolumeRow.From(v));

            await ShowContentsAsync();
            StatusText = info.Volumes.Count == 1
                ? Str.Get("VirtualDisk.Status.OneVolume")
                : Str.Format("VirtualDisk.Status.VolumesFormat", info.Volumes.Count);
        }
        finally { IsLoaded = true; }
    }

    /// <summary>The format as the metadata pane shows it. Container and filesystem names are technical
    /// notation and read the same in every language; only the raw-image name is a phrase.</summary>
    private static string FormatLabel(string format) =>
        format == DiskInfo.RawDiskFormat ? Str.Get("VirtualDisk.Info.RawDisk") : format;

    /// <summary>The partition scheme as the metadata pane shows it: GPT and MBR are names, the other two are words.</summary>
    private static string PartitionSchemeLabel(string scheme) => scheme switch
    {
        DiskInfo.NoPartitionScheme    => Str.Get("VirtualDisk.Info.NoPartitionScheme"),
        DiskInfo.OtherPartitionScheme => Str.Get("VirtualDisk.Info.OtherPartitionScheme"),
        _                             => scheme,
    };

    /// <summary>The image's contents on the pane, rooted at the image as an outline with every folder shut: a whole filesystem is not
    /// walked up front.</summary>
    private async Task ShowContentsAsync()
    {
        await Pane.Navigation.StartAt(_contents.ImagePath);
        await Pane.Listing.EntriesLoaded;
    }

    // ── Opening and closing folders ──────────────────────────────────────────

    // ── Ordering ─────────────────────────────────────────────────────────────

    // ── Actions ──────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsRecognised))]
    private async Task Extract()
    {
        var dest = await _shell.PickFolderAsync(Path.GetDirectoryName(_contents.ImagePath));
        if (string.IsNullOrEmpty(dest)) return;
        await ExtractToAsync(dest);
    }

    /// <summary>Extracts everything in the image into <paramref name="dest"/> — the Extract button's pick, or the folder the assistant
    /// names — and says where it went; false, with the failure shown in the status, when it did not.</summary>
    public async Task<bool> ExtractToAsync(string dest)
    {
        if (!await RunBusyAsync(Str.Get("VirtualDisk.Status.Extracting"), () => _contents.ExtractAllAsync(dest))) return false;
        StatusText = Str.Format("VirtualDisk.Status.ExtractedToFormat", dest);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanMount))]
    private Task Mount() => MountImageAsync();

    /// <summary>Mounts the image as a drive, asking for elevation where Windows needs it, and says how it came out.</summary>
    public Task<DiskMountOutcome> MountImageAsync() => DiskMountService.MountAsync(_shell, _contents.ImagePath);



    /// <summary>Runs <paramref name="work"/> off the UI thread with the page busy and <paramref name="status"/> shown; a failure is shown
    /// in its place and answered false.</summary>
    private async Task<bool> RunBusyAsync(string status, Func<Task> work)
    {
        var resting = StatusText;
        IsBusy = true;
        StatusText = status;
        try
        {
            await Task.Run(work);
            StatusText = resting;
            return true;
        }
        catch (Exception ex) { StatusText = ex.Message; return false; }
        finally { IsBusy = false; }
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────

    /// <summary>Held until the superblock read finishes, so the AI never sees a mid-load state.</summary>
    public bool IsContextReady => IsLoaded;

    /// <summary>The image's name as the model reads it. <see cref="FileName"/> is the person's label, which for a
    /// tab with no file is a phrase in their language.</summary>
    private string ContextFileName => _contents.HasImage ? _contents.DisplayName : "Disk image";

    public string GetContext()
    {
        if (!IsLoaded)
            return $"Virtual disk image '{ContextFileName}' — still reading…";
        // The image's own facts, not the bound display labels: the model reads English whatever the UI language.
        if (!IsRecognised || _info is not { } info)
            return $"Virtual disk image '{ContextFileName}' — unrecognised or unreadable.";
        return $"Virtual disk image '{ContextFileName}' ({info.Format}, {info.PartitionScheme}) — " +
               $"{Volumes.Count} volume{(Volumes.Count == 1 ? "" : "s")}, capacity {CapacityText}.\n" +
               "(Use list_volumes for the volume table, list_files to browse an in-disk folder, " +
               "or read_file to read one file's text — all read the image without extracting; extract_disk_image and " +
                                "mount_disk_image change the machine and ask first.)";
    }

    /// <summary>The disk-image file path — the scope this page's tools act within (aspect-4 disambiguation).</summary>
    public string? GetSecurityContext() => _contents.HasImage ? _contents.ImagePath : null;

    /// <summary>The disk image this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(_contents.ImagePath);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        .. DiskActionTools.For(this),
        // ── Read / explore (auto-run) — the disk's structure and file contents, without extracting ──
        new DelegateClientTool(
            "list_volumes",
            "List the disk image's volumes — partition scheme, filesystem, label, and used/total size — the "
          + "metadata the one-line summary only counts.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(
                IsRecognised && _info is { } info ? DiskToolAnswers.Volumes(info) : NothingLoaded())),

        new DelegateClientTool(
            "list_files",
            "List the entries directly under an in-disk folder (a volume or directory) — name, type, size. "
          + "Give the path forward-slash separated (e.g. \"docs\" or \"Volume 1/Windows\"); omit it for the "
          + "disk root. Reads one directory at a time through the image without extracting.",
            [new ClientToolParameter("path", "In-disk folder path, forward-slash separated. Empty = disk root.", Required: false)],
            ToolSafety.SafeOperation,
            async (args, _) => IsRecognised
                ? await DiskToolAnswers.FolderAsync(_contents, ToolArgs.Str(args, "path", "dir", "folder"))
                : NothingLoaded()),

        new DelegateClientTool(
            "read_file",
            "Read the text content of one file inside the disk image by its path (e.g. \"readme.txt\" or "
          + "\"docs/guide.txt\"). Reads through the image without extracting to disk; binary, oversized, or "
          + "unreadable files are refused.",
            [new ClientToolParameter("path", "The file's full in-disk path, forward-slash separated.")],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                if (!IsRecognised) return NothingLoaded();
                var inner = ToolArgs.Str(args, "path", "file", "name");
                return string.IsNullOrEmpty(inner)
                    ? ToolResult.Error("No 'path' provided.")
                    : await DiskToolAnswers.FileTextAsync(_contents, inner);
            }),
    ];

    private static ToolResult NothingLoaded() => ToolResult.Error("No readable disk image is loaded.");
}
