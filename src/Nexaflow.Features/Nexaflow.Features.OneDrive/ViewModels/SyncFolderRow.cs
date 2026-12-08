using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.OneDrive.Models;

namespace Nexaflow.Features.OneDrive.ViewModels;

/// <summary>One line of the Options list: a <see cref="SyncLocation"/> whose name and visibility are being edited.</summary>
public sealed partial class SyncFolderRow : ObservableObject
{
    private readonly SyncLocation _location;

    public SyncFolderRow(SyncLocation location)
    {
        _location = location;
        _label    = location.Label;
        _shown    = location.Shown;
    }

    public string FolderPath => _location.FolderPath;

    /// <summary>The name shown faintly while the box is empty, and the one kept when it is left so.</summary>
    public string DefaultLabel => _location.DefaultLabel;

    /// <summary>Found on this PC: its folder is fixed and it cannot be removed, only hidden.</summary>
    public bool IsDetected => _location.IsDetected;

    /// <summary>Added by the user, so removable.</summary>
    public bool IsCustom => !_location.IsDetected;

    [ObservableProperty] private string _label;

    /// <summary>Ticked to show it under This PC: a tick meaning "show this" reads better in a list than one meaning "hide this".</summary>
    [ObservableProperty] private bool _shown;

    /// <summary>The location as edited here.</summary>
    public SyncLocation Edited => _location with { Label = Label, Shown = Shown };
}
