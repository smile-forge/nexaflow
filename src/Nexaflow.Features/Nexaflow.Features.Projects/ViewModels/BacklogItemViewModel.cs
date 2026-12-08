using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// Editable backlog item. Its status is a configured status <b>key</b> resolved live against the workspace config, so a
/// deleted status shows as invalid (greyed, non-progressable) rather than being silently remapped. The forward "Progress"
/// button steps one status; the status dropdown sets any status (binding <see cref="StatusKey"/> two-way, which persists
/// via the parent). Its title and detail are saved explicitly, and it says while it holds edits not yet saved.
/// </summary>
public partial class BacklogItemViewModel : ObservableObject
{
    private readonly ProjectDetailViewModel _parent;
    private bool _suppressStatusSave;

    /// <summary>The title and detail as last saved — what <see cref="HasUnsavedChanges"/> compares against.</summary>
    private string _savedTitle;
    private string _savedDescription;

    public Guid Id { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private string _title = string.Empty;

    /// <summary>The item's detail, shown and written in by its editor — saved explicitly, through the Save button.</summary>
    public EditedDocument DescriptionDocument { get; }

    /// <summary>The item's detail, whole — markdown. Setting it loads the detail's document in its place.</summary>
    public string Description
    {
        get => DescriptionDocument.ToString();
        set
        {
            if (!string.Equals(DescriptionDocument.ToString(), value ?? string.Empty, StringComparison.Ordinal)) DescriptionDocument.Load(value);
        }
    }

    [ObservableProperty] private string _statusKey = string.Empty;

    /// <summary>Whether the title or the detail differs from what was last saved.</summary>
    public bool HasUnsavedChanges =>
        !string.Equals(Title, _savedTitle, StringComparison.Ordinal)
     || !string.Equals(Description, _savedDescription, StringComparison.Ordinal);

    /// <summary>The workspace config — the status dropdown lists its statuses.</summary>
    public ProjectsConfig Config => _parent.Config;

    private BacklogStatusDef Status => Config.Resolve(StatusKey);

    public string StatusLabel     => Status.Label;

    /// <summary>The status's colour, as a <c>Swatch.*</c> key the view resolves against the theme.</summary>
    public string StatusSwatch    => Status.SwatchKey;

    public bool   IsInvalidStatus => !Status.IsValid;
    public bool   IsCancelled     => Status.IsTerminalCancelled;
    public bool   CanProgress     => _parent.CanProgress(StatusKey);

    public BacklogItemViewModel(BacklogItem item, ProjectDetailViewModel parent)
    {
        _parent           = parent;
        Id                = item.Id;
        _title            = item.Title;
        _savedTitle       = item.Title;
        _savedDescription = item.Description;
        DescriptionDocument = new EditedDocument(item.Description);
        DescriptionDocument.Changed += (_, _) => DetailWritten();
        _statusKey        = item.StatusKey;
    }

    partial void OnTitleChanged(string value) => _parent.ItemEdited(this);

    private void DetailWritten()
    {
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        _parent.ItemEdited(this);
    }

    /// <summary>The title and detail as they stand were just saved.</summary>
    internal void MarkSaved()
    {
        _savedTitle       = Title;
        _savedDescription = Description;
        OnPropertyChanged(nameof(HasUnsavedChanges));
        _parent.ItemEdited(this);
    }

    partial void OnStatusKeyChanged(string value)
    {
        RefreshStatusView();
        if (_suppressStatusSave) return;   // programmatic (Progress / reload) — don't re-persist
        _parent.SetItemStatus(this, value);
    }

    private void RefreshStatusView()
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusSwatch));
        OnPropertyChanged(nameof(IsCancelled));
        OnPropertyChanged(nameof(IsInvalidStatus));
        OnPropertyChanged(nameof(CanProgress));
        ProgressCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Sets the status key without re-persisting — used after Progress or a reload.</summary>
    internal void SetStatusKeyQuiet(string key)
    {
        _suppressStatusSave = true;
        StatusKey = key;
        _suppressStatusSave = false;
    }

    [RelayCommand(CanExecute = nameof(CanProgress))]
    private void Progress() => _parent.ProgressItem(this);
}
