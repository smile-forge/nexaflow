using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.Model;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// What the reader does in the browser, remembered between sessions: when they opened each file and went into each folder, and
/// how often they opened each type of file — what Smart reads to tell which rows of a place are likely to matter. Kept with the
/// browser's settings (<see cref="FileBrowsingConfig"/>, the one instance every tab shares), bounded, and written a moment after
/// it changes rather than at each step.
/// <para>
/// Recorded on the UI thread; read from any, since a large place is arranged off it (<see cref="Recall"/>).
/// </para>
/// </summary>
[FeatureService]
public sealed class BrowsingHistory
{
    /// <summary>The most files and folders remembered as touched; the longest untouched go first.</summary>
    public const int MostRemembered = 1000;

    private static readonly TimeSpan SavePause = TimeSpan.FromSeconds(2);

    private readonly IShellServices _shell;
    private readonly Lock _gate = new();
    private BrowsingRecall? _recall;
    private IUiTimer? _saving;

    public BrowsingHistory(IShellServices shell, IReadOnlyDictionary<Type, IFeatureConfig> configs)
    {
        _shell = shell;
        Config = configs.TryGetValue(typeof(FileBrowsingConfig), out var config) && config is FileBrowsingConfig remembered
            ? remembered : new FileBrowsingConfig();
    }

    /// <summary>The browser's settings, which the history is kept with.</summary>
    public FileBrowsingConfig Config { get; }

    /// <summary>The reader opened the file at <paramref name="path"/>: it is touched now, and its type opened once more.</summary>
    public void Opened(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        lock (_gate)
        {
            Touch(path);
            if (extension.Length > 0) Config.OpenedTypes[extension] = Config.OpenedTypes.GetValueOrDefault(extension) + 1;
        }
        Owe();
    }

    /// <summary>The reader went into <paramref name="folder"/>: it is touched now.</summary>
    public void Entered(string folder)
    {
        lock (_gate) Touch(folder);
        Owe();
    }

    /// <summary>What the history holds now, to read from any thread; the same until something more is recorded.</summary>
    public BrowsingRecall Recall()
    {
        lock (_gate) return _recall ??= new BrowsingRecall(Config.Touched, Config.OpenedTypes);
    }

    private void Touch(string path)
    {
        Config.Touched[path] = DateTime.Now;
        while (Config.Touched.Count > MostRemembered)
            Config.Touched.Remove(Config.Touched.MinBy(touched => touched.Value).Key);
        _recall = null;
    }

    private void Owe() => (_saving ??= _shell.CreateUiDelay(SavePause, Save)).Restart();

    private void Save()
    {
        lock (_gate) _shell.SaveFeatureConfig(Config);
    }
}

/// <summary>A copy of the browsing history, safe to read from any thread: paths and extensions compared as Windows compares them.</summary>
public sealed class BrowsingRecall
{
    private readonly Dictionary<string, DateTime> _touched = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _opened = new(StringComparer.OrdinalIgnoreCase);

    public BrowsingRecall(IReadOnlyDictionary<string, DateTime> touched, IReadOnlyDictionary<string, int> openedTypes)
    {
        foreach (var (path, at) in touched)
            if (!_touched.TryGetValue(path, out var held) || held < at) _touched[path] = at;
        foreach (var (extension, times) in openedTypes)
            _opened[extension] = _opened.GetValueOrDefault(extension) + times;
    }

    /// <summary>When the reader last opened the file or went into the folder at <paramref name="path"/>; null if they have not lately.</summary>
    public DateTime? TouchedAt(string path) => _touched.TryGetValue(path, out var at) ? at : null;

    /// <summary>How many times the reader has opened a file of <paramref name="extension"/> (".pdf").</summary>
    public int TimesOpened(string extension) => _opened.GetValueOrDefault(extension);
}
