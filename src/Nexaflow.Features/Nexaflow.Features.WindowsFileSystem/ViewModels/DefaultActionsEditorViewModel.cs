using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// Options → Default Actions: the per-extension double-click overrides, and the add / edit panel that searches what an
/// extension can be opened with — built-in viewers, external apps, Windows shell verbs — for the reader to choose one.
/// Edits gather here and reach <see cref="DefaultActionsConfig"/> and <see cref="DefaultActionRegistry"/> together, on
/// the Options Save.
/// </summary>
public sealed partial class DefaultActionsEditorViewModel : ObservableObject
{
    private readonly DefaultActionsConfig _config;
    private bool _syncing;

    public DefaultActionsEditorViewModel(DefaultActionsConfig config)
    {
        _config = config;
        foreach (var o in config.Overrides)
            Overrides.Add(new DefaultActionOverride { Extension = o.Extension, Kind = o.Kind, TargetId = o.TargetId, Label = o.Label });
        Overrides.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoOverrides));
    }

    /// <summary>The overrides configured, the editor's copy until saved.</summary>
    public ObservableCollection<DefaultActionOverride> Overrides { get; } = [];

    public bool HasNoOverrides => Overrides.Count == 0;

    /// <summary>True once anything here differs from what was saved.</summary>
    [ObservableProperty] private bool _hasChanges;

    // ── The add / edit panel ─────────────────────────────────────────────────

    /// <summary>Which page is showing: the overrides (false), or the add / edit panel (true).</summary>
    [ObservableProperty] private bool _isAdding;

    [ObservableProperty] private string _addTitle = Str.Get("WindowsFileSystem.DefaultActions.AddTitle");

    /// <summary>The extension typed; every keystroke searches again what it can be opened with.</summary>
    [ObservableProperty] private string _extensionText = string.Empty;

    /// <summary>"Automatic" first, then what the extension can be opened with.</summary>
    public ObservableCollection<DefaultActionCandidate> Candidates { get; } = [];

    [ObservableProperty] private DefaultActionCandidate? _selectedCandidate;

    /// <summary>The extension the panel is about, bare: no dot, lower case.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm), nameof(CurrentExtensionLabel))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string _currentExtension = string.Empty;

    public bool CanConfirm => CurrentExtension.Length > 0;

    public string CurrentExtensionLabel => CurrentExtension.Length == 0
        ? Str.Get("WindowsFileSystem.DefaultActions.EnterExtension")
        : Str.Format("WindowsFileSystem.DefaultActions.WillFormat", CurrentExtension);

    partial void OnExtensionTextChanged(string value)
    {
        if (_syncing) return;
        RebuildCandidates();
        SelectedCandidate = Candidates.FirstOrDefault(c => c.Kind is null);   // a typed extension starts at Automatic
    }

    /// <summary>The experiences a built-in viewer opens, read once the add / edit panel first asks — finding the file actions
    /// loads the features that hold them. None until <see cref="FindViewersWith"/> says where to find them.</summary>
    private Lazy<IReadOnlyCollection<string>> _viewers = new(() => Array.Empty<string>());

    /// <summary>Finds the viewers among the file actions <paramref name="fileActionTypes"/> discovers, when the panel first asks.</summary>
    public void FindViewersWith(Func<IEnumerable<Type>> fileActionTypes)
        => _viewers = new(() => DefaultActionResolver.ViewerExperienceIds(fileActionTypes()));

    private void RebuildCandidates()
    {
        CurrentExtension = Bare(ExtensionText);

        Candidates.Clear();
        Candidates.Add(new DefaultActionCandidate(null, string.Empty, Str.Get("WindowsFileSystem.DefaultActions.Automatic"), string.Empty));
        if (CurrentExtension.Length > 0)
            foreach (var c in DefaultActionResolver.CandidatesFor(CurrentExtension, _viewers.Value))
                Candidates.Add(new DefaultActionCandidate(c.Kind, c.TargetId, c.Label, c.Group));
    }

    [RelayCommand]
    private void Add() => Open(null);

    [RelayCommand]
    private void Edit(DefaultActionOverride? existing)
    {
        if (existing is not null) Open(existing);
    }

    /// <summary>Opens the panel — empty, or on <paramref name="edit"/> with its choice selected.</summary>
    private void Open(DefaultActionOverride? edit)
    {
        _syncing = true;
        try
        {
            AddTitle = edit is null
                ? Str.Get("WindowsFileSystem.DefaultActions.AddTitle")
                : Str.Format("WindowsFileSystem.DefaultActions.EditTitleFormat", Bare(edit.Extension));
            ExtensionText = edit is null ? string.Empty : Bare(edit.Extension);
            RebuildCandidates();
            SelectedCandidate = (edit is null ? null : Candidates.FirstOrDefault(c => c.Kind == edit.Kind && c.TargetId == edit.TargetId))
                                ?? Candidates.FirstOrDefault(c => c.Kind is null);
        }
        finally { _syncing = false; }

        IsAdding = true;
    }

    [RelayCommand]
    private void Remove(DefaultActionOverride? existing)
    {
        if (existing is null || !Overrides.Remove(existing)) return;
        HasChanges = true;
    }

    /// <summary>Puts the chosen action on the extension — replacing any it had; Automatic takes the override away.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        if (Overrides.FirstOrDefault(o => string.Equals(Bare(o.Extension), CurrentExtension, StringComparison.OrdinalIgnoreCase)) is { } had)
            Overrides.Remove(had);

        if (SelectedCandidate is { Kind: { } kind } chosen)
            Overrides.Add(new DefaultActionOverride { Extension = CurrentExtension, Kind = kind, TargetId = chosen.TargetId, Label = chosen.Label });

        HasChanges = true;
        IsAdding   = false;
    }

    [RelayCommand]
    private void Cancel() => IsAdding = false;

    // ── Save ─────────────────────────────────────────────────────────────────

    public void Apply()
    {
        _config.Overrides = [.. Overrides];
        DefaultActionRegistry.Instance.Update(_config);
        HasChanges = false;
    }

    private static string Bare(string extension)
    {
        var e = extension.Trim();
        if (e.StartsWith("*.", StringComparison.Ordinal)) e = e[2..];
        return e.TrimStart('.').ToLowerInvariant();
    }
}

/// <summary>One thing an extension can be opened with, in the add / edit panel; a null <see cref="Kind"/> is Automatic.</summary>
public sealed record DefaultActionCandidate(DefaultActionKind? Kind, string TargetId, string Label, string Group)
{
    public bool HasGroup => Group.Length > 0;
}
