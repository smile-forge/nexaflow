using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>One task for the assistant, as its row shows it and its editor changes it. Everything in the editor is saved together, by
/// its Save button.</summary>
public sealed partial class AgentTaskViewModel : ObservableObject
{
    private readonly Action<AgentTaskViewModel> _edited;
    private AgentTask _saved;

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private bool _mayBacklog;
    [ObservableProperty] private bool _mayPlans;
    [ObservableProperty] private bool _mayFiles;
    [ObservableProperty] private decimal? _minutes;
    [ObservableProperty] private decimal? _steps;

    /// <summary>How its last run stands, for its row.</summary>
    [ObservableProperty] private string _rowNote = string.Empty;

    /// <summary>What to do.</summary>
    public EditedDocument TextDocument { get; }

    /// <summary>The task as last saved; for one just begun, as it was begun.</summary>
    public AgentTask Saved => _saved;

    /// <summary>Begun on the page and not saved yet.</summary>
    public bool IsNew { get; private set; }

    public Guid Id => _saved.Id;

    public bool HasUnsavedChanges => IsNew || !Same(ToModel(), _saved);

    internal AgentTaskViewModel(AgentTask task, bool isNew, Action<AgentTaskViewModel> edited)
    {
        (_saved, IsNew) = (task, isNew);
        TextDocument = new EditedDocument(task.Text);
        Fill(task);
        _edited = edited;
        TextDocument.Changed += (_, _) => Edited();
        PropertyChanged += (_, changed) => { if (changed.PropertyName is not (nameof(HasUnsavedChanges) or nameof(RowNote) or "")) Edited(); };
    }

    private void Fill(AgentTask task)
    {
        (Title, Minutes, Steps) = (task.Title, task.Minutes, task.Steps);
        (MayBacklog, MayPlans, MayFiles) = (task.May.Contains(TaskPermission.Backlog), task.May.Contains(TaskPermission.Plans), task.May.Contains(TaskPermission.Files));
    }

    private void Edited()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
        _edited(this);
    }

    /// <summary>The task as the editor has it. A limit left empty is the usual one.</summary>
    internal AgentTask ToModel()
    {
        var may = new HashSet<TaskPermission>();
        if (MayBacklog) may.Add(TaskPermission.Backlog);
        if (MayPlans)   may.Add(TaskPermission.Plans);
        if (MayFiles)   may.Add(TaskPermission.Files);
        return new AgentTask
        {
            Id = Id, Title = Title.Trim(), Text = TextDocument.ToString(), Item = _saved.Item, May = may,
            Minutes = Minutes is { } minutes ? Math.Max(1, (int)minutes) : AgentTask.UsualMinutes,
            Steps   = Steps is { } steps ? Math.Max(1, (int)steps) : AgentTask.UsualSteps,
        };
    }

    /// <summary>Shows the task as it now is on disk; one with edits not saved keeps them all.</summary>
    internal void TakeSaved(AgentTask task, bool justSaved = false)
    {
        var edited = !justSaved && !IsNew && HasUnsavedChanges;
        _saved = task;
        IsNew  = false;
        if (!edited)
        {
            Fill(task);
            if (TextDocument.ToString() != task.Text) TextDocument.Load(task.Text);
        }
        Edited();
    }

    private static bool Same(AgentTask one, AgentTask other) =>
        (one.Title, one.Text, one.Minutes, one.Steps) == (other.Title, other.Text, other.Minutes, other.Steps) && one.May.SetEquals(other.May);
}
