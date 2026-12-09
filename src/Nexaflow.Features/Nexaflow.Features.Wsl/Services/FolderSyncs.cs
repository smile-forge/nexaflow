using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Wsl.Services;

/// <summary>
/// The folders kept in sync in this workspace, run while a shell of their distro is open and stopped once the last one closes: each WSL
/// shell page holds the rules of its distro (<see cref="Hold"/>), and a rule runs once — however many of that distro's shells are open —
/// for as long as one holds it. The rules themselves are the WSL settings'; adding, editing, pausing or removing one here saves them.
/// The workspace's one instance (<see cref="FeatureServiceAttribute"/>), shared by every page.
/// </summary>
[FeatureService]
public sealed class FolderSyncs(WslConfig config, IShellServices shell, IVirtualFileSystem files)
{
    private readonly Dictionary<string, Running> _running = new(StringComparer.Ordinal);

    /// <summary>A rule's sync, and how many pages hold it.</summary>
    private sealed class Running(FolderSync sync)
    {
        public FolderSync Sync { get; } = sync;
        public int Holds { get; set; }
    }

    /// <summary>Raised on the UI thread when a rule is added, edited or removed, for the pages to list them again.</summary>
    public event Action? Changed;

    /// <summary>The rules whose distro folder is in the distro rooted at <paramref name="distroRoot"/>.</summary>
    public IReadOnlyList<FolderSyncRule> RulesOf(string distroRoot)
        => [.. config.SyncRules.Where(rule => IsIn(rule.DistroFolder, distroRoot))];

    /// <summary>The sync running for <paramref name="rule"/>; null while no page holds it.</summary>
    public FolderSync? SyncOf(FolderSyncRule rule) => _running.GetValueOrDefault(rule.Id)?.Sync;

    /// <summary>
    /// A page of the rule's distro holds it: the first hold starts it, and it runs until the last is let go. Disposing what is returned
    /// lets go. <paramref name="shownDistroPath"/> names a distro path as Linux names it.
    /// </summary>
    public IDisposable Hold(FolderSyncRule rule, Func<string, string> shownDistroPath)
    {
        if (!_running.TryGetValue(rule.Id, out var running))
        {
            running = new Running(new FolderSync(rule, files, shell, shownDistroPath));
            _running[rule.Id] = running;
            running.Sync.Start();
        }
        running.Holds++;
        return new Holding(this, rule.Id);
    }

    private void Release(string ruleId)
    {
        if (!_running.TryGetValue(ruleId, out var running) || --running.Holds > 0) return;
        running.Sync.Dispose();
        _running.Remove(ruleId);
    }

    /// <summary>Keeps <paramref name="rule"/> — a new one added, an edited one in place of its earlier self, restarting its sync.</summary>
    public void Save(FolderSyncRule rule)
    {
        var at = config.SyncRules.FindIndex(kept => kept.Id == rule.Id);
        if (at >= 0) config.SyncRules[at] = rule;
        else config.SyncRules.Add(rule);
        shell.SaveFeatureConfig(config);
        SyncOf(rule)?.Replace(rule);
        Changed?.Invoke();
    }

    /// <summary>Holds <paramref name="rule"/>, or lets it run again; kept so.</summary>
    public void SetPaused(FolderSyncRule rule, bool paused)
    {
        var edited = rule.Copy();
        edited.Paused = paused;
        Save(edited);
    }

    /// <summary>Forgets <paramref name="rule"/>: its sync stops, and what it copied stays.</summary>
    public void Remove(FolderSyncRule rule)
    {
        config.SyncRules.RemoveAll(kept => kept.Id == rule.Id);
        shell.SaveFeatureConfig(config);
        if (_running.Remove(rule.Id, out var running)) running.Sync.Dispose();
        Changed?.Invoke();
    }

    private static bool IsIn(string path, string root)
        => !string.IsNullOrEmpty(root)
           && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
           && (path.Length == root.Length || path[root.Length] is '\\' or '/');

    private sealed class Holding(FolderSyncs owner, string ruleId) : IDisposable
    {
        private bool _released;

        public void Dispose()
        {
            if (_released) return;
            _released = true;
            owner.Release(ruleId);
        }
    }
}
