using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>Something the selected note is linked to, which pressing opens.</summary>
public sealed record RelatedThing(string Id, string Type, string Title)
{
    public string Kind => ProjectWords.RelatedKind(Type);
}

/// <summary>A choice of the list's filter: one group, or every one of them.</summary>
public sealed record NoteFilter(NoteGroup? Group)
{
    public string Title => Group is { } one ? ProjectWords.Group(one) : Str.Get("Projects.Memory.All");
}

/// <summary>
/// The Memory tab: what the project remembers, by group and topic, each note edited in place and leading to what it is about. The
/// assistant reads and adds to the same notes.
/// </summary>
public sealed partial class ProjectMemoryViewModel : ObservableObject
{
    private readonly ProjectDetailViewModel _page;
    private readonly IShellServices? _shell;

    /// <summary>The notes themselves, for the assistant's tools, which change them as this tab does.</summary>
    internal ProjectMemory Memory { get; }

    /// <summary>Every note as last read, the replaced among them.</summary>
    internal IReadOnlyList<ProjectNote> Notes { get; private set; } = [];

    public IReadOnlyList<NoteFilter> Filters { get; } = [new(null), .. Enum.GetValues<NoteGroup>().Select(group => new NoteFilter(group))];

    /// <summary>The groups a note can be put in: preferences only where the page has a workspace to keep them.</summary>
    public IReadOnlyList<NoteGroup> Groups { get; }

    [ObservableProperty] private NoteFilter _filter;

    /// <summary>The rows the list shows, by group, topic and title, the replaced last.</summary>
    public RangeObservableCollection<ProjectNoteViewModel> Rows { get; } = [];

    private readonly List<ProjectNoteViewModel> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveNoteCommand))]
    private ProjectNoteViewModel? _selected;

    /// <summary>What the selected note is linked to.</summary>
    [ObservableProperty] private IReadOnlyList<RelatedThing> _related = [];

    /// <summary>Names the files that cannot be read as notes; empty when all can.</summary>
    [ObservableProperty] private string _unreadableText = string.Empty;

    [ObservableProperty] private bool _isEmpty;

    internal ProjectMemoryViewModel(ProjectDetailViewModel page, ProjectMemory memory, IShellServices? shell)
    {
        (_page, Memory, _shell) = (page, memory, shell);
        _filter = Filters[0];
        Groups  = [.. Enum.GetValues<NoteGroup>().Where(group => group != NoteGroup.Preference || memory.KeepsPreferences)];
    }

    /// <summary>Reads the notes again and shows them, keeping what is typed and not saved.</summary>
    public void Refresh()
    {
        var (notes, unreadable) = Memory.Read();
        Notes          = notes;
        UnreadableText = unreadable.Count == 0 ? string.Empty : Str.Format("Projects.Memory.UnreadableFormat", string.Join(", ", unreadable));

        var held = _rows.ToDictionary(row => row.Id);
        _rows.Clear();
        foreach (var note in notes)
        {
            if (held.Remove(note.Id, out var row)) row.TakeSaved(note);
            _rows.Add(row ?? new ProjectNoteViewModel(note, isNew: false, NoteEdited));
        }
        _rows.AddRange(held.Values.Where(row => row.HasUnsavedChanges));
        ShowRows();
    }

    private void ShowRows()
    {
        var selected = Selected;
        var shown = _rows.Where(row => Filter.Group is not { } group || row.Saved.Group == group || row.IsNew)
                         .OrderBy(row => row.IsReplaced).ThenBy(row => row.Saved.Group)
                         .ThenBy(row => row.Saved.Topic, StringComparer.CurrentCultureIgnoreCase)
                         .ThenBy(row => row.Saved.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        Rows.MatchTo<ProjectNoteViewModel>(shown, row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
        IsEmpty  = shown.Count == 0;
        Selected = selected is not null && shown.Contains(selected) ? selected : null;
        ShowRelated();
    }

    partial void OnFilterChanged(NoteFilter value) => ShowRows();
    partial void OnSelectedChanged(ProjectNoteViewModel? value) => ShowRelated();

    private void NoteEdited(ProjectNoteViewModel row)
    {
        if (ReferenceEquals(row, Selected)) SaveNoteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Selects a note, whatever the filter hides; false when there is none with that id.</summary>
    internal bool ShowNote(Guid id)
    {
        if (_rows.FirstOrDefault(row => row.Id == id) is not { } row) return false;
        if (!Rows.Contains(row)) Filter = Filters[0];
        Selected = row;
        return true;
    }

    // ── The graph ──

    /// <summary>The project's graph as the page now knows it: the conversations are those last listed.</summary>
    internal ProjectGraph Graph(IEnumerable<LinkedConversation>? conversations = null) =>
        _page.GraphOver(Notes, conversations ?? _page.Overview.Conversations.Select(one => one.Conversation));

    private void ShowRelated() => Related = Selected is not { IsNew: false } note ? [] :
        [.. Graph().Around(ProjectGraph.IdOf(note.Saved), 1)
                   .Where(found => found.Node.Type is not (ProjectGraph.GroupType or ProjectGraph.TopicType))
                   .Select(found => new RelatedThing(found.Node.Id, found.Node.Type, found.Node.Label))];

    [RelayCommand]
    private void OpenRelated(RelatedThing thing)
    {
        var id = thing.Id[(thing.Id.IndexOf(':') + 1)..];
        switch (thing.Type)
        {
            case ProjectGraph.NoteType when Guid.TryParse(id, out var note): ShowNote(note); break;
            case ProjectGraph.ItemType when Guid.TryParse(id, out var item): _page.ShowItem(item); break;
            case ProjectGraph.PlanType when Guid.TryParse(id, out var plan): _page.ShowPlan(plan); break;
            case ProjectGraph.ConversationType:                              _page.OpenConversation(id); break;
            case ProjectGraph.FileType:                                      _page.ShowProjectFile(id); break;
        }
    }

    // ── Editing ──

    /// <summary>Begins a note, in the group the list shows; it is written when it is saved.</summary>
    [RelayCommand]
    private void NewNote()
    {
        if (_page.IsReadOnly) return;
        var row = new ProjectNoteViewModel(new ProjectNote { Group = Filter.Group ?? NoteGroup.Background }, isNew: true, NoteEdited);
        _rows.Add(row);
        ShowRows();
        Selected = row;
    }

    [RelayCommand(CanExecute = nameof(CanSaveNote))]
    private void SaveNote()
    {
        if (Selected is not { } row) return;
        ProjectNote? saved = null;
        if (_page.TrySave(() => saved = Memory.Save(row.ToModel())) && saved is not null) row.TakeSaved(saved);
        Refresh();
    }

    private bool CanSaveNote() => !_page.IsReadOnly && Selected is { HasUnsavedChanges: true } row && !string.IsNullOrWhiteSpace(row.Title);

    /// <summary>Deletes the selected note once the person confirms; one never saved just goes.</summary>
    [RelayCommand]
    private async Task DeleteNote()
    {
        if (Selected is not { } row || _page.IsReadOnly) return;
        if (!row.IsNew)
        {
            if (_shell is null || !await _shell.ConfirmAsync(Str.Get("Projects.Memory.DeleteTitle"), Str.Format("Projects.Detail.DeleteMessageFormat", row.Saved.Title),
                                                             Str.Get("Projects.Detail.Delete"), Str.Get("Projects.Detail.Cancel"))) return;
            if (!_page.TrySave(() => Memory.Delete(row.Id))) return;
        }
        _rows.Remove(row);
        Refresh();
    }
}
