using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>One plan, as its row shows it and its editor changes it. Its title and text are saved together, by the Save button.</summary>
public sealed partial class ProjectPlanViewModel : ObservableObject
{
    private readonly Action<ProjectPlanViewModel> _edited;
    private ProjectPlan _saved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private string _title;

    /// <summary>Where the plan stands, by the items it became.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowNote), nameof(IsDraft), nameof(IsDone))]
    private PlanState _state;

    public EditedDocument TextDocument { get; }

    /// <summary>The plan as last saved; for one just begun, as it was begun.</summary>
    public ProjectPlan Saved => _saved;

    /// <summary>Begun on the page and not saved yet.</summary>
    public bool IsNew { get; private set; }

    public Guid Id => _saved.Id;
    public bool IsDraft => State == PlanState.Draft;
    public bool IsDone  => State == PlanState.Done;

    /// <summary>Where it stands, who wrote it and when: what its row says under the title.</summary>
    public string RowNote => ProjectWords.PlanLine(_saved, State);

    public bool HasUnsavedChanges => IsNew || Title != _saved.Title || TextDocument.ToString() != _saved.Text;

    internal ProjectPlanViewModel(ProjectPlan plan, bool isNew, Action<ProjectPlanViewModel> edited)
    {
        (_saved, IsNew, _edited, _title) = (plan, isNew, edited, plan.Title);
        TextDocument = new EditedDocument(plan.Text);
        TextDocument.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(HasUnsavedChanges));
            _edited(this);
        };
    }

    partial void OnTitleChanged(string value) => _edited(this);

    /// <summary>The plan as the editor has it.</summary>
    internal ProjectPlan ToModel() => new() { Id = Id, Title = Title.Trim(), Text = TextDocument.ToString(), Item = _saved.Item, Agreed = _saved.Agreed };

    /// <summary>Shows the plan as it now is on disk. What is typed and not saved is kept.</summary>
    internal void TakeSaved(ProjectPlan plan)
    {
        var before = _saved;
        var text   = TextDocument.ToString();
        _saved = plan;
        IsNew  = false;
        if (Title == before.Title) Title = plan.Title;
        if (text == before.Text && text != plan.Text) TextDocument.Load(plan.Text);
        OnPropertyChanged(string.Empty);
        _edited(this);
    }
}
