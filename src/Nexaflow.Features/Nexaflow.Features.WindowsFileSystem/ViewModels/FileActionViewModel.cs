using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.IO.Common.Locations;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;
/// <summary>
/// Wraps an <see cref="IFileAction"/> for presentation in the action strip.
/// Shift-held state is forwarded to <see cref="IFileAction.PerformActionAsync(string, bool, System.Threading.CancellationToken)"/>
/// as the <c>force</c> flag so individual actions can decide how to handle it.
/// </summary>
public partial class FileActionViewModel : ObservableObject
{
    private readonly IFileAction _action;
    private IReadOnlyList<string> _paths = [];

    /// <summary>Invoked after a successful action so the view can refresh the file list / tree.</summary>
    public event Action? ActionExecuted;

    /// <summary>
    /// Raised when the action failed with a user-facing reason (e.g. a paste blocked because the
    /// file is in use, or the destination isn't writable). The host shows the message; faults that
    /// aren't <see cref="FileOperationException"/> are left to propagate to the global handler.
    /// </summary>
    public event Action<string>? ActionFailed;

    /// <summary>The action did what it was asked to, on these paths.</summary>
    public event Action<IFileAction, IReadOnlyList<string>>? Performed;

    /// <summary>Raised immediately after the action executes — dims all other buttons.</summary>
    public event Action<FileActionViewModel>? FlashBegan;

    /// <summary>Raised after the flash period ends for non-refresh actions — restores other buttons.</summary>
    public event Action<FileActionViewModel>? FlashEnded;

    public IconRef Icon         => _action.Icon;
    public string DisplayName   => _action.DisplayName;

    public string AutomationId => _action.AutomationId;
    public bool   IsDestructive => _action.IsDestructive;
    public bool   IsRibbonPinnable => _action.IsRibbonPinnable;
    public ShellIconRef? IconResource => _action.IconResource;

    /// <summary>True for registry-derived shell-verb entries — the view gives these a distinct
    /// border to signal they come from the Windows registry (and can be turned off in Options
    /// via "Use registry-based file type mapping").</summary>
    public bool IsShellHandler => _action is ShellVerbAction;

    /// <summary>True when this action maps to an editable Options entry: a user-defined external
    /// app (→ External Apps) or an internal viewer (→ File Type Actions). Shell verbs and utility
    /// actions aren't user-editable, so they don't offer "Modify".</summary>
    public bool CanModify => _action is CustomAction || _action.OpensViewer;
    /// <summary>
    /// Returns <see cref="IFileAction.Tooltip"/> when set, otherwise <see cref="DisplayName"/>.
    /// Bound to the button's ToolTip in the view.
    /// </summary>
    public string ButtonTooltip => _action.Tooltip ?? DisplayName;

    /// <summary>What a double-click on the file selected does — the tile marked out from the rest.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReaderStatus))]
    private bool _isDefault;

    /// <summary>What a screen reader is told of the tile beyond its name: that it is the default, where it is.</summary>
    public string ReaderStatus => IsDefault ? Str.Get("WindowsFileSystem.ActionStrip.DefaultStatus") : string.Empty;

    /// <summary>True while the success-tick overlay is shown on this button.</summary>
    [ObservableProperty] private bool _isFlashing;

    /// <summary>True while another button in the strip is flashing (dims this one).</summary>
    [ObservableProperty] private bool _isDimmed;

    // ── Shift state ───────────────────────────────────────────────────────
    [ObservableProperty] private bool _shiftHeld;

    // ── Command ───────────────────────────────────────────────────────────

    [RelayCommand]
    private void Execute()
    {
        if (_paths.Count == 0) return;

        // Shift forces the action (Delete past the recycle bin); the view keeps ShiftHeld true while it is down.
        PerformAction(ShiftHeld);
    }

    private const int FlashDurationMs = 700;

    private async void PerformAction(bool force)
    {
        bool ok;
        try
        {
            ok = _paths.Count == 1
                ? await _action.PerformActionAsync(_paths[0], force)
                : await _action.PerformActionAsync(_paths, force);
        }
        catch (Exception ex) when (ex is FileOperationException or LocationException)
        {
            // A specific, already-friendly failure — a copy that could not finish, a location that went away — shown
            // instead of crashing.
            ActionFailed?.Invoke(ex.Message);
            return;
        }

        if (ok) Performed?.Invoke(_action, _paths);

        // Only flash the success tick when the action actually did something now (deferred
        // actions that confirm first return false) and when the action opts into the tick
        // (chooser/gateway actions like Open With suppress it).
        if (!ok || !_action.ShowsSuccessTick) return;

        // Show success state and dim all sibling buttons
        IsFlashing = true;
        FlashBegan?.Invoke(this);

        await Task.Delay(FlashDurationMs);

        IsFlashing = false;

        if (_action.RequiresRefresh)
        {
            // Refresh rebuilds the whole strip so no need to restore dim state
            ActionExecuted?.Invoke();
        }
        else
        {
            FlashEnded?.Invoke(this);
        }
    }

    public void UpdatePaths(IReadOnlyList<string> paths) => _paths = paths;

    /// <summary>Exposes the underlying action so the VM can locate actions by type.</summary>
    internal IFileAction Action => _action;

    public FileActionViewModel(IFileAction action) => _action = action;
}
