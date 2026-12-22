using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>The Plans tab: each plan written in place, agreed by the person, and followed through the backlog items it became.</summary>
public sealed partial class ProjectPlansViewModel : ObservableObject
{
    private readonly ProjectDetailViewModel _page;
    private readonly IShellServices? _shell;

    /// <summary>The plans themselves, for the assistant's tools, which write them as this tab does.</summary>
    internal ProjectPlans Plans { get; }

    /// <summary>The plans, the newest first; one begun here and not saved stands first.</summary>
    public RangeObservableCollection<ProjectPlanViewModel> Rows { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SavePlanCommand), nameof(AgreePlanCommand))]
    private ProjectPlanViewModel? _selected;

    /// <summary>The backlog items the selected plan became.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems))]
    private IReadOnlyList<OverviewItem> _items = [];

    public bool HasItems => Items.Count > 0;

    /// <summary>Names the files that cannot be read as plans; empty when all can.</summary>
    [ObservableProperty] private string _unreadableText = string.Empty;

    [ObservableProperty] private bool _isEmpty = true;

    internal ProjectPlansViewModel(ProjectDetailViewModel page, ProjectPlans plans, IShellServices? shell) => (_page, Plans, _shell) = (page, plans, shell);

    /// <summary>Reads the plans again and shows them, keeping what is typed and not saved.</summary>
    public void Refresh()
    {
        var selected = Selected;
        var (plans, unreadable) = Plans.Read();
        UnreadableText = unreadable.Count == 0 ? string.Empty : Str.Format("Projects.Plans.UnreadableFormat", string.Join(", ", unreadable));

        var backlog = _page.Backlog.Select(row => row.ToModel()).ToList();
        var held    = Rows.ToDictionary(row => row.Id);
        var rows    = new List<ProjectPlanViewModel>();
        foreach (var plan in plans)
        {
            if (held.Remove(plan.Id, out var row)) row.TakeSaved(plan);
            row ??= new ProjectPlanViewModel(plan, isNew: false, PlanEdited);
            row.State = Plans.StateOf(plan, backlog);
            rows.Add(row);
        }
        rows.InsertRange(0, held.Values.Where(row => row.HasUnsavedChanges));

        Rows.MatchTo<ProjectPlanViewModel>(rows, row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
        IsEmpty  = rows.Count == 0;
        Selected = selected is not null && rows.Contains(selected) ? selected : null;
        ShowItems();
        AgreePlanCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedChanged(ProjectPlanViewModel? value) => ShowItems();

    private void ShowItems() => Items = Selected is not { } plan ? [] :
        [.. _page.Backlog.Where(row => row.Plan == plan.Id).Select(row => new OverviewItem(row.Id, row.Title, row.StatusLabel, row.StatusSwatch, row.RowNote))];

    private void PlanEdited(ProjectPlanViewModel row)
    {
        if (!ReferenceEquals(row, Selected)) return;
        SavePlanCommand.NotifyCanExecuteChanged();
        AgreePlanCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Selects a plan; false when there is none with that id.</summary>
    internal bool ShowPlan(Guid id)
    {
        if (Rows.FirstOrDefault(row => row.Id == id) is not { } row) return false;
        Selected = row;
        return true;
    }

    [RelayCommand]
    private void OpenItem(OverviewItem item) => _page.ShowItem(item.Id);

    /// <summary>Begins a plan; it is written when it is saved.</summary>
    [RelayCommand]
    private void NewPlan()
    {
        if (_page.IsReadOnly) return;
        var row = new ProjectPlanViewModel(new ProjectPlan { Text = Str.Get("Projects.Plans.Template") }, isNew: true, PlanEdited);
        Rows.Insert(0, row);
        IsEmpty  = false;
        Selected = row;
    }

    [RelayCommand(CanExecute = nameof(CanSavePlan))]
    private void SavePlan()
    {
        if (Selected is not { } row) return;
        ProjectPlan? saved = null;
        if (_page.TrySave(() => saved = Plans.Save(row.ToModel())) && saved is not null) row.TakeSaved(saved);
        Refresh();
    }

    private bool CanSavePlan() => !_page.IsReadOnly && Selected is { HasUnsavedChanges: true } row && !string.IsNullOrWhiteSpace(row.Title);

    /// <summary>Agrees the selected draft, once the person has seen how many items it adds to the backlog. The plan is read again before
    /// they are asked, and they are asked again when it is changed elsewhere meanwhile: only what they were shown is agreed.</summary>
    [RelayCommand(CanExecute = nameof(CanAgreePlan))]
    private async Task AgreePlan()
    {
        if (Selected is not { } row || _shell is null) return;
        var agreed = false;
        while (!agreed)
        {
            Refresh();
            if (!ReferenceEquals(Selected, row) || !CanAgreePlan()) return;
            var shown = row.Saved.Text;
            var steps = ProjectPlan.StepsIn(shown).Count;
            if (!await _shell.ConfirmAsync(Str.Get("Projects.Plans.AgreeTitle"),
                                           steps == 0 ? Str.Get("Projects.Plans.AgreeNoSteps") : Str.Format("Projects.Plans.AgreeFormat", steps),
                                           Str.Get("Projects.Plans.Agree"), Str.Get("Projects.Detail.Cancel"))) return;
            if (!_page.TrySave(() => agreed = Plans.Agree(row.Id, shown).Agreed is not null)) return;
        }
        _page.ReadAgain();
    }

    /// <summary>A draft with nothing unsaved: what is agreed is what is on the page and in the file alike.</summary>
    private bool CanAgreePlan() => !_page.IsReadOnly && Selected is { IsDraft: true, HasUnsavedChanges: false };

    /// <summary>Deletes the selected plan once the person confirms; one never saved just goes.</summary>
    [RelayCommand]
    private async Task DeletePlan()
    {
        if (Selected is not { } row || _page.IsReadOnly) return;
        if (!row.IsNew)
        {
            if (_shell is null || !await _shell.ConfirmAsync(Str.Get("Projects.Plans.DeleteTitle"), Str.Format("Projects.Plans.DeleteFormat", row.Saved.Title),
                                                             Str.Get("Projects.Detail.Delete"), Str.Get("Projects.Detail.Cancel"))) return;
            if (!_page.TrySave(() => Plans.Delete(row.Id))) return;
        }
        Rows.Remove(row);
        Refresh();
    }
}
