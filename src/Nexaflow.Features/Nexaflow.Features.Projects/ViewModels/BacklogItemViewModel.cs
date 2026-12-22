using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// Editable backlog item. Its status is a configured status <b>key</b> resolved live against the workspace config, so a
/// deleted status shows as invalid (greyed, non-progressable) rather than being silently remapped. The forward "Progress"
/// button steps one status; the status and assignee dropdowns save as they are changed, through the parent. Its title, detail
/// and what it waits on are saved explicitly, and it says while it holds edits not yet saved.
/// </summary>
public partial class BacklogItemViewModel : ObservableObject
{
    private readonly ProjectDetailViewModel _parent;

    /// <summary>What is being shown is what the project says, not a choice made here: it is not saved again.</summary>
    private bool _takingSaved;

    /// <summary>The title, detail and wait as last saved — what <see cref="HasUnsavedChanges"/> compares against.</summary>
    private string _savedTitle;
    private string _savedDescription;
    private string _savedWaitingOn;

    public Guid Id { get; }

    /// <summary>The plan it was a step of, or null.</summary>
    public Guid? Plan { get; }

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

    /// <summary>Who is to do it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowNote))]
    private BacklogAssignee _assignee;

    /// <summary>Who or what holds it up; empty when nothing does.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private string _waitingOn = string.Empty;

    /// <summary>When it was added, last changed and closed, as far as each is known.</summary>
    [ObservableProperty]
    private string _datesText = string.Empty;

    /// <summary>The choices the assignee dropdown offers.</summary>
    public IReadOnlyList<BacklogAssignee> AllAssignees { get; } = [BacklogAssignee.Nobody, BacklogAssignee.Me, BacklogAssignee.Agent];

    /// <summary>Who it is for and what holds it up, as last saved: what its row says after its status.</summary>
    public string RowNote => ProjectWords.RowNote(Assignee, _savedWaitingOn);

    /// <summary>What holds it up, as last saved.</summary>
    internal string SavedWaitingOn => _savedWaitingOn;

    /// <summary>Whether something holds it up, as last saved.</summary>
    internal bool IsWaiting => _savedWaitingOn.Length > 0;

    /// <summary>Whether the title, the detail or the wait differs from what was last saved.</summary>
    public bool HasUnsavedChanges =>
        !string.Equals(Title, _savedTitle, StringComparison.Ordinal)
     || !string.Equals(Description, _savedDescription, StringComparison.Ordinal)
     || !string.Equals(WaitingOn?.Trim() ?? string.Empty, _savedWaitingOn, StringComparison.Ordinal);

    /// <summary>The workspace config — the status dropdown lists its statuses.</summary>
    public ProjectsConfig Config => _parent.Config;

    /// <summary>The status as the dropdown holds it: null while the item's status is none of the workspace's. A dropdown with nothing in
    /// it, as one is while its page is being drawn, is not a choice of no status, so null changes nothing.</summary>
    public BacklogStatusDef? ChosenStatus
    {
        get => Config.BacklogStatuses.FirstOrDefault(status => status.Key == StatusKey);
        set { if (value is not null) StatusKey = value.Key; }
    }

    private BacklogStatusDef Status => Config.Resolve(StatusKey);

    public string StatusLabel     => Status.Label;

    /// <summary>The status's colour, as a <c>Swatch.*</c> key the view resolves against the theme.</summary>
    public string StatusSwatch    => Status.SwatchKey;

    public bool   IsInvalidStatus => !Status.IsValid;
    public bool   IsCancelled     => Status.IsTerminalCancelled;
    public bool   CanProgress     => _parent.CanProgress(StatusKey);

    public BacklogItemViewModel(BacklogItem item, ProjectDetailViewModel parent)
    {
        _parent             = parent;
        Id                  = item.Id;
        Plan                = item.Plan;
        _title              = _savedTitle       = item.Title;
        _savedDescription   = item.Description;
        _waitingOn          = _savedWaitingOn   = item.WaitingOn;
        _statusKey          = item.StatusKey;
        _assignee           = item.Assignee;
        _datesText          = ProjectTimes.DatesOf(item);
        DescriptionDocument = new EditedDocument(item.Description);
        DescriptionDocument.Changed += (_, _) => DetailWritten();
    }

    /// <summary>The item as the editor has it, for saving.</summary>
    internal BacklogItem ToModel() => new()
    {
        Id = Id, Title = Title, Description = Description, StatusKey = StatusKey, Assignee = Assignee, WaitingOn = WaitingOn?.Trim() ?? string.Empty, Plan = Plan,
    };

    partial void OnTitleChanged(string value) => _parent.ItemEdited(this);

    partial void OnWaitingOnChanged(string value) => _parent.ItemEdited(this);

    private void DetailWritten()
    {
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        _parent.ItemEdited(this);
    }

    /// <summary>
    /// Shows the item as the project now has it: just saved from here, or changed by the assistant or another window. A box holding
    /// an edit not yet saved keeps it, and stands as unsaved against what the project now says.
    /// </summary>
    internal void TakeSaved(BacklogItem item)
    {
        var titleKept   = !string.Equals(Title, _savedTitle, StringComparison.Ordinal);
        var detailKept  = !string.Equals(Description, _savedDescription, StringComparison.Ordinal);
        var waitingKept = !string.Equals(WaitingOn?.Trim() ?? string.Empty, _savedWaitingOn, StringComparison.Ordinal);

        _savedTitle       = item.Title;
        _savedDescription = item.Description;
        _savedWaitingOn   = item.WaitingOn;

        _takingSaved = true;
        try
        {
            if (!titleKept)   Title       = item.Title;
            if (!detailKept)  Description = item.Description;
            if (!waitingKept) WaitingOn   = item.WaitingOn;
            StatusKey = item.StatusKey;
            Assignee  = item.Assignee;
            DatesText = ProjectTimes.DatesOf(item);
        }
        finally { _takingSaved = false; }

        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(RowNote));
        _parent.ItemEdited(this);
    }

    partial void OnStatusKeyChanged(string value)
    {
        OnPropertyChanged(nameof(ChosenStatus));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusSwatch));
        OnPropertyChanged(nameof(IsCancelled));
        OnPropertyChanged(nameof(IsInvalidStatus));
        OnPropertyChanged(nameof(CanProgress));
        ProgressCommand.NotifyCanExecuteChanged();
        if (!_takingSaved) _parent.SetItemStatus(this, value);
    }

    partial void OnAssigneeChanged(BacklogAssignee value)
    {
        if (!_takingSaved) _parent.SetItemAssignee(this, value);
    }

    [RelayCommand(CanExecute = nameof(CanProgress))]
    private void Progress() => _parent.ProgressItem(this);
}
