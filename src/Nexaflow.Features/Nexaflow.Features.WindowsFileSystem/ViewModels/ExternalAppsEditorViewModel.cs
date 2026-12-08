using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// Options → External Apps: the programs files can be opened with, each with how it is launched and which files it is
/// offered for, and whether the registry's own handlers are offered too. Edits gather here and reach
/// <see cref="ExternalAppsConfig"/> on the Options Save.
/// </summary>
public sealed partial class ExternalAppsEditorViewModel : ObservableObject
{
    private readonly ExternalAppsConfig _config;
    private IShellServices? _shell;
    private bool _loading;

    /// <summary>When set before Options opens — the file browser's "Modify" — the editor selects that app as it loads, then
    /// clears it. It is one of the config's own definitions.</summary>
    public static ExternalAppDefinition? PendingSelect { get; set; }

    public ExternalAppsEditorViewModel(ExternalAppsConfig config)
    {
        _config = config;
        _loading = true;
        try
        {
            UseRegistryMapping = config.UseRegistryMapping;
            foreach (var definition in config.Apps) Apps.Add(ExternalAppRow.FromDefinition(definition));
        }
        finally { _loading = false; }

        foreach (var row in Apps) row.PropertyChanged += OnRowChanged;
        Apps.CollectionChanged += OnAppsChanged;

        // The rows are parallel to the config's apps, so the definition the browser asked for names its row.
        if (PendingSelect is { } pending)
        {
            var at = config.Apps.IndexOf(pending);
            if (at >= 0 && at < Apps.Count) SelectedApp = Apps[at];
            PendingSelect = null;
        }
    }

    /// <summary>Handed the shell by the Options panel: its pickers and its themed confirmation.</summary>
    public void AttachShell(IShellServices shell) => _shell = shell;

    public ObservableCollection<ExternalAppRow> Apps { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedApp))]
    [NotifyCanExecuteChangedFor(nameof(RemoveAppCommand), nameof(AddRuleCommand), nameof(BrowseAppPathCommand),
                                nameof(BrowseWorkingDirectoryCommand), nameof(BrowseIconPathCommand))]
    private ExternalAppRow? _selectedApp;

    public bool HasSelectedApp => SelectedApp is not null;

    /// <summary>The launch settings past the essentials; folded away to begin with.</summary>
    [ObservableProperty] private bool _advancedExpanded;

    /// <summary>The matching rules; shown to begin with.</summary>
    [ObservableProperty] private bool _rulesExpanded = true;

    /// <summary>True while the registry's handlers are being read in, a one-off sweep that takes a moment.</summary>
    [ObservableProperty] private bool _isImporting;

    /// <summary>True once anything here differs from what was saved.</summary>
    [ObservableProperty] private bool _hasChanges;

    /// <summary>Every rule of every app can work for its kind; Save is held back until it does.</summary>
    public bool IsValid => Apps.All(a => a.AreRulesValid);

    /// <summary>Raised whenever <see cref="IsValid"/> may have changed.</summary>
    public event EventHandler? ValidityChanged;

    // ── Registry handlers ────────────────────────────────────────────────────

    /// <summary>Whether Windows' registered handlers are offered beside the apps here, and its New-menu entries read.</summary>
    [ObservableProperty] private bool _useRegistryMapping;

    partial void OnUseRegistryMappingChanged(bool value)
    {
        if (_loading) return;
        HasChanges = true;

        // Turning them off only stops the live "Open with" and New-menu entries — fully reversible — so the one question
        // is whether to keep today's handlers as apps the reader can edit. Either answer turns the handlers off.
        if (!value) _ = OfferImportAsync();
    }

    private async Task OfferImportAsync()
    {
        if (_shell is null) return;
        bool import = await _shell.ConfirmAsync(
            Str.Get("WindowsFileSystem.ExternalApps.TurnOffTitle"),
            Str.Get("WindowsFileSystem.ExternalApps.TurnOffMessage"),
            confirmLabel: Str.Get("WindowsFileSystem.ExternalApps.Import"),
            cancelLabel:  Str.Get("WindowsFileSystem.ExternalApps.DoNotImport"));
        if (import) await ImportRegistryHandlersAsync();
    }

    /// <summary>Reads the registry's "open" handlers off the UI thread and merges them in.</summary>
    private async Task ImportRegistryHandlersAsync()
    {
        IsImporting = true;
        try
        {
            Merge(await Task.Run(RegistryHandlerImport.EnumerateOpenHandlers));
        }
        finally { IsImporting = false; }
    }

    /// <summary>Adds each definition as a new app, or adds its extensions to the app already launching the same program.</summary>
    internal void Merge(IReadOnlyList<ExternalAppDefinition> definitions)
    {
        foreach (var definition in definitions)
        {
            var existing = Apps.FirstOrDefault(r => string.Equals(r.ApplicationPath, definition.ApplicationPath, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                Apps.Add(ExternalAppRow.FromDefinition(definition));
                continue;
            }

            foreach (var c in definition.Criteria)
            {
                bool already = existing.CriteriaRows.Any(r =>
                    r.TypeName == nameof(CriteriaType.Extension) && string.Equals(r.Value, c.Value, StringComparison.OrdinalIgnoreCase));
                if (!already)
                    existing.CriteriaRows.Add(new CriterionRow(CriterionRow.ExternalAppTypes) { TypeName = nameof(CriteriaType.Extension), Value = c.Value });
            }
        }
        HasChanges = true;
    }

    // ── Apps and rules ───────────────────────────────────────────────────────

    [RelayCommand]
    private void AddApp()
    {
        var row = new ExternalAppRow { DisplayName = Str.Get("WindowsFileSystem.ExternalApps.NewApp"), Id = Guid.NewGuid().ToString("N") };
        row.CriteriaRows.Add(new CriterionRow(CriterionRow.ExternalAppTypes));   // one empty extension rule to fill in
        Apps.Add(row);
        SelectedApp = row;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedApp))]
    private void RemoveApp()
    {
        if (SelectedApp is { } row) Apps.Remove(row);
    }

    [RelayCommand(CanExecute = nameof(HasSelectedApp))]
    private void AddRule() => SelectedApp?.CriteriaRows.Add(new CriterionRow(CriterionRow.ExternalAppTypes));

    [RelayCommand]
    private void RemoveRule(CriterionRow? rule)
    {
        if (rule is not null) SelectedApp?.CriteriaRows.Remove(rule);
    }

    [RelayCommand(CanExecute = nameof(HasSelectedApp))]
    private async Task BrowseAppPathAsync()
    {
        if (SelectedApp is not { } app || _shell is null) return;
        if (await _shell.PickOpenFileAsync(reach: FileReach.ThisComputer) is { Length: > 0 } picked) app.ApplicationPath = picked;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedApp))]
    private async Task BrowseWorkingDirectoryAsync()
    {
        if (SelectedApp is not { } app || _shell is null) return;
        var from = string.IsNullOrWhiteSpace(app.WorkingDirectory) ? null : app.WorkingDirectory;
        if (await _shell.PickFolderAsync(from, reach: FileReach.ThisComputer) is { Length: > 0 } picked) app.WorkingDirectory = picked;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedApp))]
    private async Task BrowseIconPathAsync()
    {
        if (SelectedApp is not { } app || _shell is null) return;
        if (await _shell.PickOpenFileAsync([".ico", ".exe", ".dll"], reach: FileReach.ThisComputer) is { Length: > 0 } picked) app.IconPath = picked;
    }

    // ── Unsaved edits ────────────────────────────────────────────────────────

    private void OnAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null) foreach (ExternalAppRow r in e.NewItems) r.PropertyChanged += OnRowChanged;
        if (e.OldItems is not null) foreach (ExternalAppRow r in e.OldItems) r.PropertyChanged -= OnRowChanged;
        HasChanges = true;
        ValidityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        HasChanges = true;
        ValidityChanged?.Invoke(this, EventArgs.Empty);
    }

    // ── Save ─────────────────────────────────────────────────────────────────

    public void Apply()
    {
        _config.UseRegistryMapping = UseRegistryMapping;
        _config.Apps = [.. Apps.Select(r => r.ToDefinition())];
        ExternalAppRegistry.Instance.Update(_config);
        // Registry-derived New-menu entries follow the same switch: the registry sweep starts or stops with it.
        ShellNewRegistry.Instance.Update(_config.UseRegistryMapping);
        HasChanges = false;
    }
}
