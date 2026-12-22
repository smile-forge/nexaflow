using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>One note of the project's memory, as its row shows it and its editor changes it. Everything in the editor is saved
/// together, by its Save button.</summary>
public sealed partial class ProjectNoteViewModel : ObservableObject
{
    private readonly Action<ProjectNoteViewModel> _edited;
    private ProjectNote _saved;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private string _title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private string _topic;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnsavedChanges))]
    private NoteGroup _group;

    public EditedDocument TextDocument { get; }

    /// <summary>The note as last saved; for one just begun, as it was begun.</summary>
    public ProjectNote Saved => _saved;

    /// <summary>Begun on the page and not saved yet.</summary>
    public bool IsNew { get; private set; }

    public Guid Id => _saved.Id;

    /// <summary>The group and topic as last saved, and who wrote it when: what its row says under the title.</summary>
    public string RowNote => ProjectWords.NoteLine(_saved);

    public bool IsReplaced => _saved.ReplacedBy is not null;

    public bool HasUnsavedChanges => IsNew || Title != _saved.Title || (Topic ?? string.Empty).Trim() != _saved.Topic || Group != _saved.Group
                                  || TextDocument.ToString() != _saved.Text;

    internal ProjectNoteViewModel(ProjectNote note, bool isNew, Action<ProjectNoteViewModel> edited)
    {
        (_saved, IsNew, _edited) = (note, isNew, edited);
        (_title, _topic, _group) = (note.Title, note.Topic, note.Group);
        TextDocument = new EditedDocument(note.Text);
        TextDocument.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(HasUnsavedChanges));
            _edited(this);
        };
    }

    partial void OnTitleChanged(string value) => _edited(this);
    partial void OnTopicChanged(string value) => _edited(this);
    partial void OnGroupChanged(NoteGroup value) => _edited(this);

    /// <summary>The note as the editor has it.</summary>
    internal ProjectNote ToModel() => new()
    {
        Id = Id, Title = Title.Trim(), Topic = (Topic ?? string.Empty).Trim(), Group = Group, Text = TextDocument.ToString(),
        About = _saved.About, Conversation = _saved.Conversation, ReplacedBy = _saved.ReplacedBy,
    };

    /// <summary>Shows the note as it now is on disk. What is typed and not saved is kept.</summary>
    internal void TakeSaved(ProjectNote note)
    {
        var before = _saved;
        var text   = TextDocument.ToString();
        _saved = note;
        IsNew  = false;
        if (Title == before.Title) Title = note.Title;
        if ((Topic ?? string.Empty).Trim() == before.Topic) Topic = note.Topic;
        if (Group == before.Group) Group = note.Group;
        if (text == before.Text && text != note.Text) TextDocument.Load(note.Text);
        OnPropertyChanged(string.Empty);
        _edited(this);
    }
}
