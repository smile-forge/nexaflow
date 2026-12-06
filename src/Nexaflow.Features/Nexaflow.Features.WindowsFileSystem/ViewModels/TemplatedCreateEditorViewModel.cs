using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// Options → Templates: the file kinds New can make from a template file of the reader's — each one's name, icon,
/// extension and template. On the Options Save each picked file is copied into the template store, and a second Save
/// copies nothing again.
/// </summary>
public sealed partial class TemplatedCreateEditorViewModel : ObservableObject
{
    private readonly TemplatedCreateConfig _config;
    private IShellServices? _shell;
    private bool _syncing;

    public TemplatedCreateEditorViewModel(TemplatedCreateConfig config)
    {
        _config = config;
        foreach (var definition in config.Templates)
        {
            var row = TemplateRow.FromDefinition(definition);
            row.PropertyChanged += OnRowChanged;
            Templates.Add(row);
        }
        Templates.CollectionChanged += OnTemplatesChanged;
    }

    /// <summary>Handed the shell by the Options panel, for its file picker.</summary>
    public void AttachShell(IShellServices shell) => _shell = shell;

    public ObservableCollection<TemplateRow> Templates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTemplate))]
    [NotifyCanExecuteChangedFor(nameof(RemoveTemplateCommand), nameof(BrowseTemplateCommand))]
    private TemplateRow? _selectedTemplate;

    public bool HasSelectedTemplate => SelectedTemplate is not null;

    /// <summary>True once anything here differs from what was saved.</summary>
    [ObservableProperty] private bool _hasChanges;

    [RelayCommand]
    private void AddTemplate()
    {
        var row = new TemplateRow { Name = Str.Get("WindowsFileSystem.Templates.NewTemplate") };
        Templates.Add(row);
        SelectedTemplate = row;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTemplate))]
    private void RemoveTemplate()
    {
        if (SelectedTemplate is { } row) Templates.Remove(row);
    }

    /// <summary>Picks the template file; a template still named as made, or with no extension, takes the file's.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedTemplate))]
    private async Task BrowseTemplateAsync()
    {
        if (SelectedTemplate is not { } row || _shell is null) return;
        if (await _shell.PickOpenFileAsync() is not { Length: > 0 } picked) return;

        row.SourcePath = picked;
        if (string.IsNullOrWhiteSpace(row.Name) || row.Name == Str.Get("WindowsFileSystem.Templates.NewTemplate"))
            row.Name = Path.GetFileNameWithoutExtension(picked);
        if (string.IsNullOrWhiteSpace(row.FileExtension))
            row.FileExtension = Path.GetExtension(picked);
    }

    private void OnTemplatesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null) foreach (TemplateRow r in e.NewItems) r.PropertyChanged += OnRowChanged;
        if (e.OldItems is not null) foreach (TemplateRow r in e.OldItems) r.PropertyChanged -= OnRowChanged;
        if (!_syncing) HasChanges = true;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_syncing) HasChanges = true;
    }

    public void Apply()
    {
        var definitions = Templates.Select(r => r.ToDefinition()).ToList();
        TemplateStore.SaveTemplates(TemplatedCreateRegistry.Instance.TemplatesDir, definitions);

        _config.Templates = definitions;
        TemplatedCreateRegistry.Instance.Update(_config);

        // The stored names, and the picked paths the store has taken, go back into the rows, so a second Save copies nothing.
        _syncing = true;
        try
        {
            for (int i = 0; i < Templates.Count && i < definitions.Count; i++)
            {
                Templates[i].TemplateFileName = definitions[i].TemplateFileName;
                Templates[i].SourcePath       = definitions[i].SourcePath;
            }
        }
        finally { _syncing = false; }

        HasChanges = false;
    }
}

/// <summary>One file kind New makes from a template, as Options → Templates edits it.</summary>
public sealed partial class TemplateRow : ObservableObject
{
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _icon = "📄";
    [ObservableProperty] private string _fileExtension = string.Empty;

    /// <summary>The file picked to become the template; empty once the store has taken it.</summary>
    [ObservableProperty] private string _sourcePath = string.Empty;

    /// <summary>The template's name in the store; empty until a Save has stored it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStoredTemplate))]
    private string _templateFileName = string.Empty;

    public bool HasStoredTemplate => TemplateFileName.Length > 0;

    public TemplateDefinition ToDefinition() => new()
    {
        Name             = Name,
        Icon             = Icon,
        FileExtension    = FileExtension,
        SourcePath       = SourcePath,
        TemplateFileName = TemplateFileName,
    };

    public static TemplateRow FromDefinition(TemplateDefinition definition) => new()
    {
        Name             = definition.Name,
        Icon             = string.IsNullOrEmpty(definition.Icon) ? "📄" : definition.Icon,
        FileExtension    = definition.FileExtension,
        SourcePath       = definition.SourcePath,
        TemplateFileName = definition.TemplateFileName,
    };
}
