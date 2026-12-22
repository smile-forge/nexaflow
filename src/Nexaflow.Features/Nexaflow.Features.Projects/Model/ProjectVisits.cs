using System.IO;
using System.Text.Json;
using Nexaflow.Features.Common;

using Nexaflow.IO.Common;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// When the person was last on each project's page, kept for the workspace on this machine rather than with the project: it says
/// something of the person, not of the work. The file is read when a project is first opened and written in the background.
/// </summary>
[FeatureService]
[LocalDiskOnly("the visits file in the workspace's own local folder under %LOCALAPPDATA% - never a path a person opened from a location")]
public sealed class ProjectVisits(IWorkspaceLocalData local)
{
    private const string FolderName = "Projects";
    private const string FileName   = "visits.json";

    private readonly Lock _gate = new();
    private Dictionary<Guid, DateTime>? _visits;
    private Task _writing = Task.CompletedTask;

    private string FilePath => Path.Combine(local.FolderFor(FolderName), FileName);

    /// <summary>When <paramref name="project"/>'s page was last open, in UTC; null for one never opened here.</summary>
    public DateTime? LastVisit(Guid project)
    {
        lock (_gate) return Visits().TryGetValue(project, out var at) ? at : null;
    }

    /// <summary>The person is on <paramref name="project"/>'s page at <paramref name="at"/>, in UTC.</summary>
    public void Remember(Guid project, DateTime at)
    {
        lock (_gate)
        {
            var visits = Visits();
            visits[project] = at;
            var written = new Dictionary<Guid, DateTime>(visits);
            _writing = _writing.ContinueWith(_ => Write(written), TaskScheduler.Default);
        }
    }

    /// <summary>Done when every visit so far is on the disk.</summary>
    public Task WhenWrittenAsync()
    {
        lock (_gate) return _writing;
    }

    private Dictionary<Guid, DateTime> Visits()
    {
        if (_visits is not null) return _visits;
        try
        {
            if (File.Exists(FilePath)) _visits = JsonSerializer.Deserialize<Dictionary<Guid, DateTime>>(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }   // as if never opened
        return _visits ??= [];
    }

    private void Write(Dictionary<Guid, DateTime> visits)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var written = FilePath + ".new";
            File.WriteAllText(written, JsonSerializer.Serialize(visits));
            File.Move(written, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the next visit writes them all again
    }
}
