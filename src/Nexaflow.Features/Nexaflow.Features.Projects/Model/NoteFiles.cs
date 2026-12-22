using System.Globalization;
using System.IO;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A folder of notes, a markdown file each, named by the note's id: a project's <c>memory</c> folder, or the workspace's
/// preferences. What a file holds that is not known here stays in it.
/// </summary>
[LocalDiskOnly("the .nf folder of a project, or the workspace's own local folder - never a path a person opened from a location")]
public sealed class NoteFiles(string folder)
{
    public string Folder { get; } = folder;

    private string PathOf(Guid id) => Path.Combine(Folder, id.ToString("D") + ".md");

    /// <summary>Every note, and the names of the files that cannot be read as one: a damaged note costs that note and no other.</summary>
    public (IReadOnlyList<ProjectNote> Notes, IReadOnlyList<string> Unreadable) ReadAll()
    {
        if (!Directory.Exists(Folder)) return ([], []);
        var notes      = new List<ProjectNote>();
        var unreadable = new List<string>();
        foreach (var path in Directory.EnumerateFiles(Folder, "*.md"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id)) continue;   // a person's own file
            try { if (Read(id) is { } note) notes.Add(note); }
            catch (ProjectFileException) { unreadable.Add(Path.GetFileName(path)); }
        }
        return ([.. notes.OrderBy(note => note.Created).ThenBy(note => note.Id)], unreadable);
    }

    /// <summary>One note, or null when there is none with that id.</summary>
    /// <exception cref="ProjectFileException">Its file cannot be read.</exception>
    public ProjectNote? Read(Guid id) => ProjectStore.Reading(PathOf(id), text =>
    {
        var file = HeadedMarkdown.Parse(text);
        return new ProjectNote
        {
            Id           = id,
            Group        = Enum.TryParse<NoteGroup>(file["group"], ignoreCase: true, out var group) ? group : throw new InvalidDataException("it names no group there is."),
            Title        = file["title"] ?? string.Empty,
            Topic        = file["topic"] ?? string.Empty,
            Text         = file.Body,
            About        = [.. (file["about"] ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            By           = Enum.TryParse<ProjectActor>(file["by"], ignoreCase: true, out var by) ? by : ProjectActor.Person,
            Conversation = file["conversation"],
            ReplacedBy   = Guid.TryParse(file["replaced by"], out var next) ? next : null,
            Created      = ProjectStore.Time(file["created"]),
            Changed      = ProjectStore.Time(file["changed"]),
        };
    });

    /// <exception cref="ProjectFileException">Its file cannot be read, or cannot be written.</exception>
    public void Write(ProjectNote note)
    {
        var file = ProjectStore.Reading(PathOf(note.Id), HeadedMarkdown.Parse) ?? new HeadedMarkdown();
        file["title"]        = note.Title;
        file["group"]        = note.Group.ToString().ToLowerInvariant();
        file["topic"]        = note.Topic.Length == 0 ? null : note.Topic;
        file["about"]        = note.About.Count == 0 ? null : string.Join("; ", note.About);
        file["by"]           = note.By.ToString().ToLowerInvariant();
        file["conversation"] = note.Conversation;
        file["replaced by"]  = note.ReplacedBy?.ToString("D", CultureInfo.InvariantCulture);
        file["created"]      = ProjectStore.Text(note.Created);
        file["changed"]      = ProjectStore.Text(note.Changed);
        file.Body            = note.Text;
        ProjectStore.Replace(PathOf(note.Id), file.ToString());
    }

    /// <exception cref="ProjectFileException">Its file cannot be deleted.</exception>
    public void Delete(Guid id) => ProjectStore.Delete(PathOf(id));
}
