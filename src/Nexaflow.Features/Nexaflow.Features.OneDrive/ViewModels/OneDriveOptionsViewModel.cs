using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.OneDrive.Models;
using Nexaflow.Features.OneDrive.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.OneDrive.ViewModels;

/// <summary>
/// Options → OneDrive: the detected sync folders and the hand-added ones in one list, each renamed or hidden in place; a folder
/// added through the shell's folder picker, and an added one removed. Edits stay here until <see cref="Apply"/>, since the config
/// it is handed is the live one.
/// </summary>
public sealed partial class OneDriveOptionsViewModel : ObservableObject
{
    private readonly OneDriveConfig _config;
    private IShellServices? _shell;

    public OneDriveOptionsViewModel(OneDriveConfig config, OneDriveDetector detector)
    {
        _config = config;
        foreach (var location in SyncLocations.Read(detector, config)) Add(new SyncFolderRow(location));
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Handed the shell by the Options panel, for its folder picker.</summary>
    public void AttachShell(IShellServices shell) => _shell = shell;

    /// <summary>The detected locations in registry order, then the added ones.</summary>
    public ObservableCollection<SyncFolderRow> Rows { get; } = [];

    /// <summary>Nothing detected and nothing added: the page says so rather than showing an empty list.</summary>
    public bool IsEmpty => Rows.Count == 0;

    /// <summary>True once anything here differs from what was last applied.</summary>
    [ObservableProperty] private bool _hasChanges;

    /// <summary>Why the folder last picked was not added; null while there is nothing to say.</summary>
    [ObservableProperty] private string? _addNotice;

    /// <summary>Asks for a folder and lists it, unless it is listed already, in which case it says under which name.</summary>
    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (_shell is null) return;
        AddNotice = null;

        var picked = await _shell.PickFolderAsync(StartFolder(), reach: FileReach.ThisComputer);
        if (string.IsNullOrWhiteSpace(picked)) return;

        if (Rows.FirstOrDefault(r => SyncLocations.SameFolder(r.FolderPath, picked)) is { } listed)
        {
            AddNotice = Str.Format("OneDrive.Options.AlreadyListed", listed.Edited.ShownLabel);
            return;
        }

        Add(new SyncFolderRow(SyncLocations.Added(picked)));
        HasChanges = true;
    }

    /// <summary>Takes an added folder off the list; a detected one is only ever hidden.</summary>
    [RelayCommand]
    private void RemoveFolder(SyncFolderRow? row)
    {
        if (row is not { IsCustom: true } || !Rows.Remove(row)) return;
        row.PropertyChanged -= OnRowEdited;
        AddNotice  = null;
        HasChanges = true;
    }

    /// <summary>Writes the list into the config and tells an open This PC to read it again.</summary>
    public void Apply()
    {
        SyncLocations.Store(Rows.Select(r => r.Edited), _config);
        HasChanges = false;
        _config.RaiseChanged();
    }

    private void Add(SyncFolderRow row)
    {
        row.PropertyChanged += OnRowEdited;
        Rows.Add(row);
    }

    private void OnRowEdited(object? sender, PropertyChangedEventArgs e) => HasChanges = true;

    /// <summary>Where the picker opens: the first sync folder found, since a folder worth adding is most often beside it, else
    /// the user's own folder.</summary>
    private string StartFolder()
        => Rows.FirstOrDefault(r => r.IsDetected)?.FolderPath
        ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
