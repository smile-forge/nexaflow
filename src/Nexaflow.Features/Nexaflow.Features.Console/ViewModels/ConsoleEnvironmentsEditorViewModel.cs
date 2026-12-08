using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Console.ViewModels;

/// <summary>One environment as the editor edits it: its name, tab title, start-up command and variables as <c>NAME=value</c> lines.</summary>
public sealed partial class EnvironmentRow : ObservableObject
{
    private Dictionary<string, string> _overrides;

    public EnvironmentRow(TerminalEnvironment source)
    {
        _name           = source.Name;
        _tabTitle       = source.TabTitle;
        _initialCommand = source.InitialCommand;
        _overrides      = new Dictionary<string, string>(source.EnvOverrides, StringComparer.OrdinalIgnoreCase);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string _name;

    [ObservableProperty] private string _tabTitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    private string? _initialCommand;

    /// <summary>True when the name is empty or another environment has it too (the field rings red).</summary>
    [ObservableProperty] private bool _hasNameError;

    /// <summary>The variables as editable <c>NAME=value</c> lines; <c>;</c> separates them too.</summary>
    public string OverridesText
    {
        get => string.Join(Environment.NewLine, _overrides.Select(kv => $"{kv.Key}={kv.Value}"));
        set
        {
            _overrides = ParseOverrides(value);
            OnPropertyChanged();
        }
    }

    /// <summary>The list row's second line: the start-up command, or a note that there is none.</summary>
    public string Summary
        => string.IsNullOrWhiteSpace(InitialCommand) ? Str.Get("Console.Environments.NoStartupCommand") : InitialCommand.Trim();

    public TerminalEnvironment ToModel() => new()
    {
        Name           = Name,
        TabTitle       = TabTitle,
        InitialCommand = string.IsNullOrWhiteSpace(InitialCommand) ? null : InitialCommand,
        EnvOverrides   = new Dictionary<string, string>(_overrides, StringComparer.OrdinalIgnoreCase),
    };

    private static Dictionary<string, string> ParseOverrides(string? text)
    {
        var parsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (text ?? string.Empty).Split([';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            parsed[part[..eq].Trim()] = part[(eq + 1)..].Trim();
        }
        return parsed;
    }
}

/// <summary>A folder the launch picker remembers an environment for.</summary>
public sealed partial class LocationDefaultRow : ObservableObject
{
    public LocationDefaultRow(string folderPath, string envName)
    {
        FolderPath = folderPath;
        _envName   = envName;
    }

    public string FolderPath { get; }

    /// <summary>The environment the folder opens in. A selector that loses its item while the names are rebuilt says nothing: only a
    /// name chosen changes it.</summary>
    public string? EnvName
    {
        get => _envName;
        set
        {
            if (string.IsNullOrEmpty(value)) return;
            SetProperty(ref _envName, value);
        }
    }

    private string _envName;

    /// <summary>True when the environment pinned here no longer exists (the row rings red).</summary>
    [ObservableProperty] private bool _isStale;
}

/// <summary>
/// The Configure panel's editor for the console's environments: a list to pick one from and a form to edit it, and the folders the launch
/// picker remembers an environment for, in a section that opens. It keeps the rules of rearranging them (<see cref="ConsoleEnvironmentEditing"/>):
/// a name must be there and be one environment's only; at least one environment stays; an environment renamed takes the folders pinned
/// to it along, and one removed lets them go; a folder pinned to a name no environment has any more is marked. Nothing is written to
/// the config until the panel saves (<see cref="Apply"/>).
/// </summary>
public sealed partial class ConsoleEnvironmentsEditorViewModel : ObservableObject
{
    private readonly ConsoleConfig _config;

    // Each row's name as it last was, so a rename can carry the folders pinned to it along.
    private readonly Dictionary<EnvironmentRow, string> _lastNames = [];

    private IShellServices? _shell;
    private bool _loading;

    public ConsoleEnvironmentsEditorViewModel(ConsoleConfig config)
    {
        _config = config;
        _loading = true;

        Environments.CollectionChanged += OnEnvironmentsChanged;
        foreach (var env in config.Environments) Environments.Add(new EnvironmentRow(env));
        if (Environments.Count == 0)
            Environments.Add(new EnvironmentRow(new TerminalEnvironment
            {
                Name     = Str.Get("Console.Environments.DefaultName"),
                TabTitle = Str.Get("Console.Page.Title"),
            }));

        Locations.CollectionChanged += OnLocationsChanged;
        foreach (var binding in config.FolderBindings) Locations.Add(new LocationDefaultRow(binding.FolderPath, binding.EnvName));

        _loading   = false;
        Selected   = Environments.FirstOrDefault();
        HasChanges = false;
        Revalidate();
    }

    /// <summary>The environments, in order.</summary>
    public ObservableCollection<EnvironmentRow> Environments { get; } = [];

    /// <summary>The folders that remember an environment.</summary>
    public ObservableCollection<LocationDefaultRow> Locations { get; } = [];

    /// <summary>The names a folder can be pinned to: every environment's, each once.</summary>
    public ObservableCollection<string> EnvironmentNames { get; } = [];

    /// <summary>The environment the form edits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(BrowseInitialCommandCommand))]
    private EnvironmentRow? _selected;

    public bool HasSelection => Selected is not null;

    /// <summary>Whether the remembered folders' section is open.</summary>
    [ObservableProperty] private bool _locationsExpanded;

    public bool HasLocations => Locations.Count > 0;

    /// <summary>How many folders remember one, beside the section's title; nothing when none do.</summary>
    public string LocationsCount => Locations.Count > 0 ? $"({Locations.Count})" : string.Empty;

    /// <summary>Whether anything differs from the saved config.</summary>
    [ObservableProperty] private bool _hasChanges;

    /// <summary>Whether it can be saved: every environment has a name, and no two the same.</summary>
    [ObservableProperty] private bool _isValid = true;

    /// <summary>What changed or whether it can be saved — the panel's Save follows.</summary>
    public event EventHandler? Changed;

    /// <summary>The window's shell: its file picker browses for a start-up command.</summary>
    public void AttachShell(IShellServices shell)
    {
        _shell = shell;
        BrowseInitialCommandCommand.NotifyCanExecuteChanged();
    }

    // ── Environments ──────────────────────────────────────────────────────

    [RelayCommand]
    private void Add()
    {
        var row = new EnvironmentRow(new TerminalEnvironment
        {
            Name     = ConsoleEnvironmentEditing.UniqueName(Str.Get("Console.Environments.NewName"), Environments.Select(r => r.Name)),
            TabTitle = Str.Get("Console.Page.Title"),
        });
        Environments.Add(row);
        Selected = row;
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        if (Selected is not { } row || !CanRemove()) return;
        int at = Environments.IndexOf(row);
        Environments.Remove(row);   // its pinned folders go with it
        Selected = Environments.ElementAtOrDefault(Math.Max(0, at - 1)) ?? Environments.FirstOrDefault();
    }

    /// <summary>The last environment cannot go: a console needs one to open with.</summary>
    private bool CanRemove() => Selected is not null && ConsoleEnvironmentEditing.CanRemoveEnvironment(Environments.Count);

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private async Task BrowseInitialCommand()
    {
        if (_shell is null || Selected is not { } row) return;
        if (await _shell.PickOpenFileAsync([".exe", ".bat", ".cmd", ".com"], reach: FileReach.ThisComputer) is { } file)
            row.InitialCommand = file.Contains(' ') ? $"\"{file}\"" : file;
    }

    private bool CanBrowse() => _shell is not null && Selected is not null;

    private void OnEnvironmentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (EnvironmentRow row in e.OldItems)
            {
                row.PropertyChanged -= OnEnvironmentChanged;
                _lastNames.Remove(row);
                ForgetLocationsOf(row.Name);   // a removed environment stays pinned nowhere
            }
        if (e.NewItems is not null)
            foreach (EnvironmentRow row in e.NewItems)
            {
                _lastNames[row] = row.Name;
                row.PropertyChanged += OnEnvironmentChanged;
            }

        RebuildNames();
        RemoveCommand.NotifyCanExecuteChanged();
        Touched();
    }

    private void OnEnvironmentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EnvironmentRow.HasNameError) or nameof(EnvironmentRow.Summary)) return;
        if (e.PropertyName == nameof(EnvironmentRow.Name) && sender is EnvironmentRow row)
        {
            CarryLocations(row);
            RebuildNames();
        }
        Touched();
    }

    /// <summary>Takes a renamed environment's pinned folders along to its new name — unless another environment still has the old one.</summary>
    private void CarryLocations(EnvironmentRow row)
    {
        var renamed = row.Name;
        var old     = _lastNames.TryGetValue(row, out var was) ? was : renamed;
        _lastNames[row] = renamed;
        if (!ConsoleEnvironmentEditing.ShouldMigrateBindings(old, renamed, Environments.Where(r => r != row).Select(r => r.Name))) return;
        foreach (var location in Locations.Where(l => string.Equals(l.EnvName, old, StringComparison.OrdinalIgnoreCase)).ToList())
            location.EnvName = renamed;
    }

    // ── Remembered folders ────────────────────────────────────────────────

    [RelayCommand]
    private void RemoveLocation(LocationDefaultRow? location)
    {
        if (location is not null) Locations.Remove(location);
    }

    private void OnLocationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null) foreach (LocationDefaultRow row in e.OldItems) row.PropertyChanged -= OnLocationChanged;
        if (e.NewItems is not null) foreach (LocationDefaultRow row in e.NewItems) row.PropertyChanged += OnLocationChanged;
        OnPropertyChanged(nameof(HasLocations));
        OnPropertyChanged(nameof(LocationsCount));
        Touched();
    }

    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LocationDefaultRow.IsStale)) return;
        Touched();
    }

    private void ForgetLocationsOf(string envName)
    {
        if (string.IsNullOrWhiteSpace(envName)) return;
        foreach (var location in Locations.Where(l => string.Equals(l.EnvName, envName, StringComparison.OrdinalIgnoreCase)).ToList())
            Locations.Remove(location);
    }

    // ── What follows from it ──────────────────────────────────────────────

    /// <summary>Reconciles the names in place, so a selector keeps its choice when an unrelated name changes.</summary>
    private void RebuildNames()
    {
        var wanted = Environments.Select(r => r.Name).Where(n => !string.IsNullOrWhiteSpace(n))
                                 .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (int at = EnvironmentNames.Count - 1; at >= 0; at--)
            if (!wanted.Contains(EnvironmentNames[at], StringComparer.OrdinalIgnoreCase)) EnvironmentNames.RemoveAt(at);
        foreach (var name in wanted)
            if (!EnvironmentNames.Contains(name, StringComparer.OrdinalIgnoreCase)) EnvironmentNames.Add(name);
    }

    private void Touched()
    {
        if (_loading) return;
        Revalidate();
        HasChanges = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Revalidate()
    {
        var counts = Environments.Select(r => (r.Name ?? string.Empty).Trim()).Where(n => n.Length > 0)
                                 .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        bool valid = true;
        foreach (var row in Environments)
        {
            var name = (row.Name ?? string.Empty).Trim();
            row.HasNameError = name.Length == 0 || counts.GetValueOrDefault(name) > 1;
            valid &= !row.HasNameError;
        }
        foreach (var location in Locations)
            location.IsStale = !string.IsNullOrWhiteSpace(location.EnvName)
                               && !Environments.Any(r => string.Equals(r.Name, location.EnvName, StringComparison.OrdinalIgnoreCase));
        IsValid = valid;
    }

    /// <summary>Writes the environments and the remembered folders to the config.</summary>
    public void Apply()
    {
        _config.Environments   = [.. Environments.Select(r => r.ToModel())];
        _config.FolderBindings = [.. Locations.Where(l => !string.IsNullOrWhiteSpace(l.FolderPath) && !string.IsNullOrWhiteSpace(l.EnvName))
                                              .Select(l => new TerminalEnvBinding { FolderPath = l.FolderPath, EnvName = l.EnvName! })];
        HasChanges = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
