using System.Text.Json;

using Nexaflow.Features.Common;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Web.Model;

/// <summary>
/// The zoom each site is read at in a workspace's Web tabs, as a browser remembers it: set on a page — Ctrl+wheel, Ctrl+plus or the
/// zoom chip — it holds on every page of that site, in every tab, until set back to 100%. Kept on this machine in the workspace's
/// local folder (<see cref="IWorkspaceLocalData"/>), a site by its host; the files on this PC count as one site. The file is small,
/// read once the first time a zoom is asked for, and written afresh off the UI thread on each change.
/// </summary>
[FeatureService]
[LocalDiskOnly("the zoom file in the workspace's own local folder under %LOCALAPPDATA% - never a path a person opened from a location")]
public sealed class WebZoomLevels(IWorkspaceLocalData local)
{
    /// <summary>A site read as it is drawn.</summary>
    public const int Unzoomed = 100;

    private const string FolderName = "Web";
    private const string FileName   = "zoom.json";

    private readonly Lock _gate = new();
    private Dictionary<string, int>? _levels;
    private Task _writing = Task.CompletedTask;

    private string FilePath => Path.Combine(local.FolderFor(FolderName), FileName);

    /// <summary>The zoom <paramref name="address"/>'s site is read at, in percent: <see cref="Unzoomed"/> for one never zoomed, or no site.</summary>
    public int For(Uri? address)
    {
        if (SiteOf(address) is not { } site) return Unzoomed;
        lock (_gate) return Levels().GetValueOrDefault(site, Unzoomed);
    }

    /// <summary><paramref name="address"/>'s site is now read at <paramref name="percent"/>: remembered, and forgotten at 100%.</summary>
    public void Remember(Uri? address, int percent)
    {
        if (SiteOf(address) is not { } site || percent <= 0) return;
        lock (_gate)
        {
            var levels = Levels();
            if (levels.GetValueOrDefault(site, Unzoomed) == percent) return;

            if (percent == Unzoomed) levels.Remove(site);
            else levels[site] = percent;

            var written = new Dictionary<string, int>(levels, StringComparer.Ordinal);
            _writing = _writing.ContinueWith(_ => Write(written), TaskScheduler.Default);
        }
    }

    /// <summary>Done when every change so far is on the disk.</summary>
    internal Task WhenWrittenAsync()
    {
        lock (_gate) return _writing;
    }

    /// <summary>The site an address is part of: a web page's host, or the files on this PC as one; null for anything else.</summary>
    internal static string? SiteOf(Uri? address) => address switch
    {
        { IsFile: true } => "file:",
        { Scheme: "http" or "https", Host.Length: > 0 } web => web.Host.ToLowerInvariant(),
        _ => null,
    };

    private Dictionary<string, int> Levels()
    {
        if (_levels is not null) return _levels;
        _levels = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(FilePath)) is { } read)
                foreach (var (site, percent) in read)
                    if (percent > 0 && percent != Unzoomed) _levels[site] = percent;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unreadable: every site at 100%, and the next change writes it afresh.
        }
        return _levels;
    }

    private void Write(Dictionary<string, int> levels)
    {
        try
        {
            var path = FilePath;
            if (levels.Count == 0)
            {
                File.Delete(path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var fresh = path + ".new";
            File.WriteAllText(fresh, JsonSerializer.Serialize(levels));
            File.Move(fresh, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept for this session; written with the next change.
        }
    }
}
