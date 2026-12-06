using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>One external app as Options → External Apps edits it: how it is launched, and the rules (any of which) a
/// file must match for it to be offered.</summary>
public sealed partial class ExternalAppRow : ObservableObject
{
    public static IReadOnlyList<ChoiceOption> MultiFileOptions => ChoiceOption.MultiFileModes();

    public ExternalAppRow() => CriteriaRows.CollectionChanged += OnCriteriaChanged;

    /// <summary>Stable identity carried through edits so Default Action overrides keep naming this app. Set on creation,
    /// import or load; one is minted on save when still empty.</summary>
    public string Id { get; set; } = string.Empty;

    [ObservableProperty] private string _displayName      = string.Empty;
    [ObservableProperty] private string _applicationPath  = string.Empty;
    [ObservableProperty] private string _arguments        = string.Empty;
    [ObservableProperty] private string _workingDirectory = string.Empty;
    [ObservableProperty] private string _iconPath         = string.Empty;
    [ObservableProperty] private string _multiFileName    = nameof(MultiFileMode.SingleFileOnly);

    /// <summary>The file-matching rules, any of which offers the app. The only thing matching reads.</summary>
    public ObservableCollection<CriterionRow> CriteriaRows { get; } = [];

    public bool HasCriteria => CriteriaRows.Count > 0;

    /// <summary>The list row's second line: the rules' values.</summary>
    public string ListLabel => CriteriaRows.Count == 0
        ? Str.Get("WindowsFileSystem.ExternalApps.NoRules")
        : string.Join(", ", CriteriaRows.Where(r => !string.IsNullOrWhiteSpace(r.Value)).Select(r => r.Value));

    public bool AreRulesValid => CriteriaRows.All(c => c.IsValid);

    public ExternalAppDefinition ToDefinition() => new()
    {
        Id               = string.IsNullOrEmpty(Id) ? Guid.NewGuid().ToString("N") : Id,
        Extension        = string.Empty,   // the legacy field is retired — matching is by rules only
        DisplayName      = DisplayName,
        ApplicationPath  = ApplicationPath,
        Arguments        = Arguments,
        WorkingDirectory = WorkingDirectory,
        IconPath         = IconPath,
        MultiFile        = Enum.TryParse<MultiFileMode>(MultiFileName, out var mode) ? mode : MultiFileMode.SingleFileOnly,
        Criteria         = [.. CriteriaRows.Select(r => r.ToCriteria()).Where(c => !string.IsNullOrWhiteSpace(c.Value))],
    };

    public static ExternalAppRow FromDefinition(ExternalAppDefinition definition)
    {
        var row = new ExternalAppRow
        {
            Id               = definition.Id,
            DisplayName      = definition.DisplayName,
            ApplicationPath  = definition.ApplicationPath,
            Arguments        = definition.Arguments,
            WorkingDirectory = definition.WorkingDirectory,
            IconPath         = definition.IconPath,
            MultiFileName    = definition.MultiFile.ToString(),
        };

        if (definition.Criteria.Count > 0)
            foreach (var c in definition.Criteria) row.CriteriaRows.Add(CriterionRow.From(c, CriterionRow.ExternalAppTypes));
        else if (!string.IsNullOrWhiteSpace(definition.Extension))   // the legacy single-extension field, carried over
            row.CriteriaRows.Add(new CriterionRow(CriterionRow.ExternalAppTypes)
            {
                TypeName = nameof(CriteriaType.Extension),
                Value    = ToExtensionGlob(definition.Extension),
            });

        return row;
    }

    /// <summary>A legacy extension ("slnx", ".slnx", "*.slnx", "*") as the glob a rule holds.</summary>
    private static string ToExtensionGlob(string extension)
    {
        var e = extension.Trim();
        if (e is "*" or "*.*") return "*";
        if (e.StartsWith("*.", StringComparison.Ordinal)) return e;
        e = e.TrimStart('.');
        return e.Length == 0 ? "*" : "*." + e;
    }

    // An edit to a rule is an edit to the app: the editor's dirty tracking hears it, and the list line follows it.
    private void OnCriteriaChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null) foreach (CriterionRow r in e.NewItems) r.PropertyChanged += OnCriterionChanged;
        if (e.OldItems is not null) foreach (CriterionRow r in e.OldItems) r.PropertyChanged -= OnCriterionChanged;
        OnRulesChanged();
    }

    private void OnCriterionChanged(object? sender, PropertyChangedEventArgs e) => OnRulesChanged();

    private void OnRulesChanged()
    {
        OnPropertyChanged(nameof(HasCriteria));
        OnPropertyChanged(nameof(ListLabel));
        OnPropertyChanged(nameof(AreRulesValid));
    }
}
