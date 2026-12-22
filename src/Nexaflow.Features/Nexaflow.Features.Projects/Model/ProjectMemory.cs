namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// What a project remembers: its notes, and the workspace's preferences beside them. Notes are written through here, so each change
/// is in the project's history, says who made it, and a note replaced points at the one that took its place.
/// </summary>
public sealed class ProjectMemory(ProjectOperations ops, string folderName, ProjectPreferences? preferences = null)
{
    private NoteFiles ProjectFiles => new(ProjectStore.MemoryFolderOf(System.IO.Path.Combine(ops.RootPath, folderName)));

    /// <summary>Whether preferences can be kept: not where the page is given no workspace.</summary>
    public bool KeepsPreferences => preferences is not null;

    /// <summary>Every note, the replaced ones among them, and the names of the files that cannot be read.</summary>
    public (IReadOnlyList<ProjectNote> Notes, IReadOnlyList<string> Unreadable) Read()
    {
        var own    = ProjectFiles.ReadAll();
        var shared = preferences?.Files.ReadAll() ?? ([], []);
        return ([.. own.Notes, .. shared.Notes], [.. own.Unreadable, .. shared.Unreadable]);
    }

    public ProjectNote? Find(Guid id) => ProjectFiles.Read(id) ?? preferences?.Files.Read(id);

    /// <summary>Adds <paramref name="note"/>, in place of <paramref name="replaces"/> when it is given.</summary>
    /// <exception cref="ArgumentException">There is no note to replace, it has been replaced already, or preferences cannot be kept here.</exception>
    /// <exception cref="ProjectFileException">A file cannot be read or written.</exception>
    public ProjectNote Add(ProjectNote note, Guid? replaces = null)
    {
        var project = ops.WritableProject(folderName);
        var old     = replaces is { } id ? Find(id) ?? throw new ArgumentException($"Note {id} not found.") : null;
        if (old is { ReplacedBy: not null }) throw new ArgumentException($"Note {old.Id} has already been replaced.");

        note.By      = ops.Actor;
        note.Created = note.Changed = ops.Now;
        FilesFor(note.Group).Write(note);
        if (old is not null)
        {
            old.ReplacedBy = note.Id;
            FilesFor(old.Group).Write(old);
        }
        Record(project, note, old is null ? ProjectChangeKind.NoteAdded : ProjectChangeKind.NoteReplaced, old?.Title);
        return note;
    }

    /// <summary>Saves what an editor holds of a note. One changed between a project's group and a preference moves between their
    /// folders; one deleted since the editor read it is put back.</summary>
    /// <exception cref="ProjectFileException">A file cannot be read or written.</exception>
    public ProjectNote Save(ProjectNote edited)
    {
        var project = ops.WritableProject(folderName);
        var before  = Find(edited.Id);
        edited.By      = before?.By ?? ops.Actor;
        edited.Created = before?.Created ?? ops.Now;
        edited.Changed = ops.Now;
        FilesFor(edited.Group).Write(edited);
        if (before is not null && FilesFor(before.Group).Folder != FilesFor(edited.Group).Folder) FilesFor(before.Group).Delete(edited.Id);
        Record(project, edited, before is null ? ProjectChangeKind.NoteAdded : ProjectChangeKind.NoteEdited);
        return edited;
    }

    /// <summary>Deletes a note for good; nothing to do for one that is not there. One it replaced holds again.</summary>
    /// <exception cref="ProjectFileException">A file cannot be read, written or deleted.</exception>
    public void Delete(Guid id)
    {
        var project = ops.WritableProject(folderName);
        if (Find(id) is not { } note) return;
        FilesFor(note.Group).Delete(id);
        foreach (var replaced in Read().Notes.Where(other => other.ReplacedBy == id))
        {
            replaced.ReplacedBy = note.ReplacedBy;
            FilesFor(replaced.Group).Write(replaced);
        }
        Record(project, note, ProjectChangeKind.NoteDeleted);
    }

    private NoteFiles FilesFor(NoteGroup group) => group != NoteGroup.Preference ? ProjectFiles
        : preferences?.Files ?? throw new ArgumentException("Preferences cannot be kept here.");

    /// <summary>A preference is the workspace's, so it is no part of this project's history.</summary>
    private void Record(string project, ProjectNote note, ProjectChangeKind kind, string? from = null)
    {
        if (note.Group != NoteGroup.Preference)
            ProjectOperations.Record(project, new ProjectActivityEntry(ops.Now, ops.Actor, kind, note.Id, note.Title, from));
    }
}
