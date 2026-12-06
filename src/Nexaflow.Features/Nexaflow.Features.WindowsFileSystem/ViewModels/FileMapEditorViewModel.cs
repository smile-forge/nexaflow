using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// Options → File Type Actions: the tree of file-open experiences, and the file-matching rules of the one selected, with
/// the bundled defaults to go back to. Leaving an experience saves it — an untouched one is not rewritten, so a
/// registry-derived mapping that was only looked at stays the registry's — so the one on screen is the only one that can
/// hold unsaved edits.
/// </summary>
public sealed partial class FileMapEditorViewModel : ObservableObject
{
    private readonly FileMapManager _maps;

    /// <summary>When set before Options opens — the file browser's "Modify" — the editor selects this experience as it
    /// loads, then clears it.</summary>
    public static string? PendingExperienceId { get; set; }

    public FileMapEditorViewModel(FileMapManager maps)
    {
        _maps = maps;
        Criteria.CollectionChanged += OnCriteriaChanged;
    }

    /// <summary>The experience tree: the one root, "/", shown as File.</summary>
    public ObservableCollection<ExperienceNode> Roots { get; } = [];

    /// <summary>The rules of the selected experience, the editor's copy until saved.</summary>
    public ObservableCollection<CriterionRow> Criteria { get; } = [];

    /// <summary>Raised whenever <see cref="HasChanges"/> or <see cref="IsValid"/> may have changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Builds the tree, and selects the experience the browser's "Modify" asked for.</summary>
    public void Load()
    {
        Roots.Clear();
        var root = new ExperienceNode(Str.Get("WindowsFileSystem.FileMap.RootNode"), "/");
        Roots.Add(root);

        foreach (var id in _maps.GetAllExperienceIds())
        {
            if (id == "/") continue;

            var parts = id.TrimStart('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var level = root.Children;
            var built = string.Empty;
            foreach (var part in parts)
            {
                built += "/" + part;
                var node = level.FirstOrDefault(n => n.Segment == part);
                if (node is null) level.Add(node = new ExperienceNode(part, built));
                level = node.Children;
            }
        }

        if (PendingExperienceId is { Length: > 0 } pending)
        {
            PendingExperienceId = null;
            SelectedNode = Find(Roots, pending);
            if (SelectedNode is null) SelectedMapping = MappingFor(pending);
        }
    }

    private static ExperienceNode? Find(IEnumerable<ExperienceNode> level, string fullId)
    {
        foreach (var node in level)
        {
            if (string.Equals(node.FullId, fullId, StringComparison.OrdinalIgnoreCase)) return node;
            if (Find(node.Children, fullId) is { } below) return below;
        }
        return null;
    }

    // ── The selected experience ──────────────────────────────────────────────

    [ObservableProperty] private ExperienceNode? _selectedNode;

    partial void OnSelectedNodeChanging(ExperienceNode? value) => SaveCurrentMapping();

    partial void OnSelectedNodeChanged(ExperienceNode? value)
        => SelectedMapping = value is null ? null : MappingFor(value.FullId);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedMapping), nameof(ExperienceId), nameof(ExperienceDescription))]
    private ExperienceMapping? _selectedMapping;

    public bool HasSelectedMapping => SelectedMapping is not null;

    public string ExperienceId => SelectedMapping?.ExperienceId ?? string.Empty;

    /// <summary>Says when the rules came from the registry rather than from the user or the bundled defaults.</summary>
    public string ExperienceDescription => SelectedMapping?.Source == MappingSource.Registry
        ? Str.Get("WindowsFileSystem.FileMap.RegistryDerived")
        : string.Empty;

    private ExperienceMapping MappingFor(string id)
        => _maps.GetMapping(id) ?? new ExperienceMapping { ExperienceId = id, Source = MappingSource.User };

    partial void OnSelectedMappingChanged(ExperienceMapping? value)
    {
        Criteria.Clear();
        ResetConfirmPending = false;   // a pending confirm does not carry across experiences
        if (value is not null)
            foreach (var criteria in value.Criteria)
                Criteria.Add(CriterionRow.From(criteria, CriterionRow.AllTypes));
        UpdateCanReset();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ── Validity and unsaved edits ───────────────────────────────────────────

    public bool IsValid => Criteria.All(c => c.IsValid);

    public bool HasChanges => SelectedMapping is { } mapping && !RowsMatchSaved(mapping);

    /// <summary>True when the rows are the mapping's saved rules, in order, kind and value alike.</summary>
    private bool RowsMatchSaved(ExperienceMapping mapping)
        => Criteria.Select(r => (r.TypeName, r.Value))
                   .SequenceEqual(mapping.Criteria.Select(c => (c.Type.ToString(), c.Value)));

    private void OnCriteriaChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null) foreach (CriterionRow r in e.NewItems) r.PropertyChanged += OnCriterionChanged;
        if (e.OldItems is not null) foreach (CriterionRow r in e.OldItems) r.PropertyChanged -= OnCriterionChanged;
        OnRulesChanged();
    }

    private void OnCriterionChanged(object? sender, PropertyChangedEventArgs e) => OnRulesChanged();

    private void OnRulesChanged()
    {
        UpdateCanReset();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ── Rules ────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void AddCriterion() => Criteria.Add(new CriterionRow(CriterionRow.AllTypes));

    [RelayCommand]
    private void RemoveCriterion(CriterionRow? row)
    {
        if (row is not null) Criteria.Remove(row);
    }

    // ── Reset to the bundled default ─────────────────────────────────────────
    // Asked inline rather than through the shell's confirmation, which cannot stack above the Options panel hosting this.

    /// <summary>True when the selected experience has a bundled default and its rules differ from it — when a reset would
    /// change something. Blank values are ignored: they match nothing.</summary>
    [ObservableProperty] private bool _canResetToDefault;

    /// <summary>True while the inline "reset to default?" step is showing.</summary>
    [ObservableProperty] private bool _resetConfirmPending;

    private void UpdateCanReset()
    {
        var bundled = SelectedMapping is null ? null : _maps.GetBundledDefault(SelectedMapping.ExperienceId);
        CanResetToDefault = bundled is not null && !RowsMatch(bundled);
    }

    private bool RowsMatch(ExperienceMapping bundled)
    {
        static IEnumerable<string> Normalize(IEnumerable<(string Type, string Value)> items) =>
            items.Where(i => !string.IsNullOrWhiteSpace(i.Value))
                 .Select(i => i.Type + "|" + i.Value.Trim().ToLowerInvariant())
                 .OrderBy(s => s, StringComparer.Ordinal);

        return Normalize(Criteria.Select(r => (r.TypeName, r.Value)))
            .SequenceEqual(Normalize(bundled.Criteria.Select(c => (c.Type.ToString(), c.Value))));
    }

    [RelayCommand]
    private void ResetToDefault()
    {
        if (SelectedMapping is not null) ResetConfirmPending = true;
    }

    [RelayCommand]
    private void CancelReset() => ResetConfirmPending = false;

    /// <summary>Restores the bundled rules and shows them. Saved at once — as leaving an experience saves it.</summary>
    [RelayCommand]
    private void ConfirmReset()
    {
        ResetConfirmPending = false;
        if (SelectedMapping is null) return;
        var id = SelectedMapping.ExperienceId;
        if (_maps.ResetToDefault(id) is null) return;
        SelectedMapping = _maps.GetMapping(id);
    }

    // ── Save ─────────────────────────────────────────────────────────────────

    /// <summary>Saves the experience on screen — the Options Save, and leaving it for another.</summary>
    public void Apply() => SaveCurrentMapping();

    private void SaveCurrentMapping()
    {
        if (SelectedMapping is null || !HasChanges) return;
        SelectedMapping.Criteria.Clear();
        foreach (var row in Criteria)
            SelectedMapping.Criteria.Add(row.ToCriteria());
        SelectedMapping.Source = MappingSource.User;
        _maps.SaveMapping(SelectedMapping);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
