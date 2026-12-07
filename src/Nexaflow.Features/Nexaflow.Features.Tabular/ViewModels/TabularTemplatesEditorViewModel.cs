using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Tabular.Templates;
using Nexaflow.Localization;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// Options → Tabular Templates: the saved templates, each renamed in place or removed. Nothing reaches the saved set until
/// <see cref="Apply"/> (Options' Save); until then <see cref="HasChanges"/> says whether anything would.
/// </summary>
public sealed partial class TabularTemplatesEditorViewModel : ObservableObject
{
    private readonly TabularTemplatesConfig _config;

    public TabularTemplatesEditorViewModel(TabularTemplatesConfig config)
    {
        _config = config;
        Rows    = [.. config.Templates.Select(template => new TabularTemplateRow(template))];
        foreach (var row in Rows) row.PropertyChanged += OnRowEdited;
        Rows.CollectionChanged += OnRowsChanged;
    }

    public ObservableCollection<TabularTemplateRow> Rows { get; }

    /// <summary>Whether a template was renamed or removed since the page opened or last saved.</summary>
    [ObservableProperty] private bool _hasChanges;

    /// <summary>Whether there is no template to show — the page says how to make one.</summary>
    public bool IsEmpty => Rows.Count == 0;

    [RelayCommand]
    private void Remove(TabularTemplateRow? row)
    {
        if (row is not null) Rows.Remove(row);
    }

    /// <summary>Writes the names and what is left into the saved set.</summary>
    public void Apply()
    {
        foreach (var row in Rows) row.Template.Name = row.Name.Trim();
        _config.Templates = [.. Rows.Select(row => row.Template)];
        HasChanges = false;
    }

    private void OnRowEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabularTemplateRow.Name)) HasChanges = true;
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(IsEmpty));
        HasChanges = true;
    }
}

/// <summary>A saved template as the Options page lists it: its name, editable, and where and to what it applies.</summary>
public sealed partial class TabularTemplateRow : ObservableObject
{
    public TabularTemplateRow(TabularTemplate template)
    {
        Template = template;
        _name    = template.Name;
        var from = template.FieldCount;
        var to   = template.FinalHeaders?.Length ?? from;
        ColumnsSummary = from == to
            ? Str.Format("Tabular.Options.ColumnsFormat", from)
            : Str.Format("Tabular.Options.ColumnsChangedFormat", from, to);
    }

    public TabularTemplate Template { get; }

    [ObservableProperty] private string _name;

    public string ScopeSummary => Template.ScopeSummary;

    /// <summary>How many columns the template was made over, and how many it leaves.</summary>
    public string ColumnsSummary { get; }
}
