using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// A project's history file: one change a line, only ever added to. A line that cannot be read — cut short, or written by a
/// newer version — is passed over and left where it is.
/// </summary>
[LocalDiskOnly("the .nf folder of a project under the projects folder chosen in the Projects settings")]
public static class ProjectHistory
{
    /// <summary>How long a person's edits of the same thing count as one: the name and description are saved as they are typed.</summary>
    public static readonly TimeSpan OneSitting = TimeSpan.FromMinutes(10);

    /// <summary>How much of the end of the file is read: some two thousand changes.</summary>
    private const int BytesRead = 256 * 1024;

    /// <summary>Enough of the end of the file to hold its last line.</summary>
    private const int BytesOfLastLine = 8 * 1024;

    private static readonly Lock _writing = new();

    private static readonly JsonSerializerOptions _json = new()
    {
        DefaultIgnoreCondition      = JsonIgnoreCondition.WhenWritingNull,
        Encoder                     = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        Converters                  = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Adds <paramref name="entry"/> to the history at <paramref name="path"/>. A person still editing what the last line says
    /// they edited adds no line of their own. The change itself is already saved, so a history that cannot be written loses
    /// the line and nothing else.
    /// </summary>
    public static void Append(string path, ProjectActivityEntry entry)
    {
        lock (_writing)
        {
            try
            {
                using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
                var end = TailOf(file, BytesOfLastLine);
                if (ContinuesLast(end, entry)) File.SetLastWriteTimeUtc(file.SafeFileHandle, entry.At);   // when the project last changed
                else
                {
                    var line = JsonSerializer.Serialize(entry, _json) + "\n";
                    if (end.Length > 0 && !end.EndsWith('\n')) line = "\n" + line;   // the last line was cut short
                    file.Seek(0, SeekOrigin.End);
                    file.Write(Encoding.UTF8.GetBytes(line));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The changes in the history at <paramref name="path"/>, oldest first; none when there is no history yet.</summary>
    public static IReadOnlyList<ProjectActivityEntry> Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return [.. EntriesIn(TailOf(file, BytesRead))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool ContinuesLast(string end, ProjectActivityEntry entry) =>
        entry is { By: ProjectActor.Person, Kind: ProjectChangeKind.DetailsEdited or ProjectChangeKind.CriteriaChanged or ProjectChangeKind.ItemEdited or ProjectChangeKind.NoteEdited or ProjectChangeKind.PlanEdited or ProjectChangeKind.TaskEdited }
        && EntriesIn(end).LastOrDefault() is { } last
        && last.By == entry.By && last.Kind == entry.Kind && last.Item == entry.Item
        && entry.At - last.At < OneSitting;

    private static IEnumerable<ProjectActivityEntry> EntriesIn(string lines)
    {
        foreach (var line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            ProjectActivityEntry? entry = null;
            try { entry = JsonSerializer.Deserialize<ProjectActivityEntry>(line, _json); }
            catch (JsonException) { }
            if (entry is not null) yield return entry;
        }
    }

    /// <summary>The last <paramref name="bytes"/> of the file, from the start of a line.</summary>
    private static string TailOf(FileStream file, int bytes)
    {
        var from = Math.Max(0, file.Length - bytes);
        file.Seek(from, SeekOrigin.Begin);
        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var text = reader.ReadToEnd();
        return from == 0 ? text : text[(text.IndexOf('\n') + 1)..];
    }
}
