using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.ViewModels;

/// <summary>A way a folder can be kept in sync, with the words the editor shows for it.</summary>
public sealed record WslSyncDirection(SyncDirection Direction, string Label);

// ── Folders kept in sync ──────────────────────────────────────────────────────
//
// A folder of this PC and one of the distro kept the same, one way, while a shell of the distro is open: this page holds its distro's
// rules (FolderSyncs, the workspace's one hub, runs each once however many shells hold it) and lets go of them as it closes, which stops
// them once no shell of the distro is left. The Sync panel lists them with where each stands, and its editor adds and changes them.
public sealed partial class WslShellViewModel
{
    private readonly FolderSyncs _syncs;
    private readonly string _distroRoot;
    private readonly Dictionary<string, IDisposable> _syncHolds = new(StringComparer.Ordinal);

    /// <summary>The folders kept in sync with this distro, as they stand.</summary>
    public ObservableCollection<FolderSync> Syncs { get; } = [];

    /// <summary>Whether any folder is kept in sync with this distro.</summary>
    public bool HasSyncs => Syncs.Count > 0;

    /// <summary>Whether a folder is being kept in sync now — what the remote shows while the tab is out of sight.</summary>
    public bool IsSyncing => Syncs.Any(sync => sync.IsActive);

    /// <summary>The syncs, as the remote says them: how many folders are kept in sync.</summary>
    public string SyncSummary => Str.Format("Wsl.Sync.RemoteFormat", Syncs.Count(sync => sync.IsActive));

    /// <summary>Holds this distro's rules, lets go of the ones gone, and lists them as they stand.</summary>
    private void HoldSyncs()
    {
        if (_disposed) return;
        var rules = _syncs.RulesOf(_distroRoot);
        foreach (var gone in _syncHolds.Keys.Where(id => rules.All(rule => rule.Id != id)).ToList())
        {
            _syncHolds[gone].Dispose();
            _syncHolds.Remove(gone);
        }
        foreach (var rule in rules)
            if (!_syncHolds.ContainsKey(rule.Id)) _syncHolds[rule.Id] = _syncs.Hold(rule, _session.Dialect.ShowPath);

        foreach (var shown in Syncs) shown.PropertyChanged -= OnSyncChanged;
        Syncs.Clear();
        foreach (var rule in rules)
            if (_syncs.SyncOf(rule) is { } sync)
            {
                sync.PropertyChanged += OnSyncChanged;
                Syncs.Add(sync);
            }
        OnPropertyChanged(nameof(HasSyncs));
        OnSyncChanged(this, new PropertyChangedEventArgs(nameof(FolderSync.State)));
    }

    private void OnSyncRulesChanged() => HoldSyncs();

    private void OnSyncChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FolderSync.State)) return;
        OnPropertyChanged(nameof(IsSyncing));
        OnPropertyChanged(nameof(SyncSummary));
        ReconcileRemote();
    }

    private void LetGoOfSyncs()
    {
        _syncs.Changed -= OnSyncRulesChanged;
        foreach (var shown in Syncs) shown.PropertyChanged -= OnSyncChanged;
        foreach (var hold in _syncHolds.Values) hold.Dispose();
        _syncHolds.Clear();
    }

    [RelayCommand]
    private void PauseSync(FolderSync? sync)
    {
        if (sync is not null) _syncs.SetPaused(sync.Rule, paused: true);
    }

    [RelayCommand]
    private void ResumeSync(FolderSync? sync)
    {
        if (sync is not null) _syncs.SetPaused(sync.Rule, paused: false);
    }

    /// <summary>Forgets a sync, once the person says so; what it copied stays where it is.</summary>
    [RelayCommand]
    private async Task RemoveSync(FolderSync? sync)
    {
        if (sync is null) return;
        if (await _shell.ConfirmAsync(Str.Get("Wsl.Sync.RemoveTitle"),
                                      Str.Format("Wsl.Sync.RemoveFormat", sync.Rule.WindowsFolder, sync.ShownDistroFolder)))
            _syncs.Remove(sync.Rule);
    }

    // ── The sync editor ───────────────────────────────────────────────────

    // The rule being edited; null while a new one is being made.
    private FolderSyncRule? _editingSync;

    [ObservableProperty] private bool _syncEditVisible;
    [ObservableProperty] private string _syncWindowsFolder = string.Empty;
    [ObservableProperty] private string _syncLinuxFolder = string.Empty;
    [ObservableProperty] private string _syncInclude = string.Empty;
    [ObservableProperty] private string _syncExclude = FolderSyncRule.DefaultExclude;
    [ObservableProperty] private bool _syncMirrorDeletes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncDirectionChoice))]
    private SyncDirection _syncDirection = SyncDirection.ToDistro;

    /// <summary>The ways a folder can be kept in sync, each with its words.</summary>
    public IReadOnlyList<WslSyncDirection> SyncDirectionChoices { get; } =
    [
        new(SyncDirection.ToDistro,  Str.Get("Wsl.Sync.ToDistro")),
        new(SyncDirection.ToWindows, Str.Get("Wsl.Sync.ToWindows")),
    ];

    /// <summary>The way chosen in the editor, as the selector shows it.</summary>
    public WslSyncDirection? SyncDirectionChoice
    {
        get => SyncDirectionChoices.FirstOrDefault(choice => choice.Direction == SyncDirection);
        set { if (value is not null) SyncDirection = value.Direction; }
    }

    /// <summary>A new sync, of the shell's folder to start with.</summary>
    [RelayCommand]
    private void AddSync()
    {
        _editingSync      = null;
        SyncWindowsFolder = string.Empty;
        SyncLinuxFolder   = ShownPath;
        SyncDirection     = SyncDirection.ToDistro;
        SyncInclude       = string.Empty;
        SyncExclude       = FolderSyncRule.DefaultExclude;
        SyncMirrorDeletes = false;
        SyncEditVisible   = true;
    }

    [RelayCommand]
    private void EditSync(FolderSync? sync)
    {
        if (sync is null) return;
        _editingSync      = sync.Rule;
        SyncWindowsFolder = sync.Rule.WindowsFolder;
        SyncLinuxFolder   = sync.ShownDistroFolder;
        SyncDirection     = sync.Rule.Direction;
        SyncInclude       = sync.Rule.Include;
        SyncExclude       = sync.Rule.Exclude;
        SyncMirrorDeletes = sync.Rule.MirrorDeletes;
        SyncEditVisible   = true;
    }

    /// <summary>The folder of this PC, picked.</summary>
    [RelayCommand]
    private async Task PickSyncWindowsFolder()
    {
        if (await _shell.PickFolderAsync(SyncWindowsFolder.Length > 0 ? SyncWindowsFolder : null) is { Length: > 0 } picked)
            SyncWindowsFolder = picked;
    }

    /// <summary>Keeps the edit: a folder of this PC and a folder of this distro, as Linux names it. Either one that cannot be is refused,
    /// and the editor stays.</summary>
    [RelayCommand]
    private void ConfirmSync()
    {
        var windows = SyncWindowsFolder.Trim();
        if (!Path.IsPathFullyQualified(windows)
            || _session.Route.Files.TryToVirtual(windows) is { } sameDistro && sameDistro.StartsWith(_distroRoot, StringComparison.OrdinalIgnoreCase))
        {
            _shell.ShowError(Str.Format("Wsl.Sync.NotWindowsFormat", windows));
            return;
        }
        if (_session.Dialect.ToFolder(SyncLinuxFolder.Trim()) is not { } distro || !distro.StartsWith(_distroRoot, StringComparison.OrdinalIgnoreCase))
        {
            _shell.ShowError(Str.Format("Wsl.Sync.NotLinuxFormat", SyncLinuxFolder.Trim()));
            return;
        }

        var rule = _editingSync?.Copy() ?? new FolderSyncRule();
        rule.WindowsFolder = windows;
        rule.DistroFolder  = distro;
        rule.Direction     = SyncDirection;
        rule.Include       = SyncInclude.Trim();
        rule.Exclude       = SyncExclude.Trim();
        rule.MirrorDeletes = SyncMirrorDeletes;
        SyncEditVisible    = false;
        _syncs.Save(rule);
    }

    [RelayCommand]
    private void CancelSync() => SyncEditVisible = false;
}
