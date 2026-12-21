using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.IO.Common.Locations;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// Owns discovery, construction and caching of the file-system feature contracts: <see cref="IFileAction"/>,
/// <see cref="IFolderAction"/>, <see cref="IFileCreateAction"/>, <see cref="IFileCreateWithOptions"/>, <see cref="IFolderViewlet"/>
/// and <see cref="IThisPcItemProvider"/>.
/// <para>
/// Every one the features offer is known from the discovery index the moment the registry is made, with no feature's assembly
/// loaded (<see cref="IDiscoveredTypes"/>), and is built only when it is first needed: a selection builds the actions its files'
/// types can take (<see cref="PrepareFileActionsAsync"/>), a folder selection the folder actions, the New picker the kinds of new
/// item. What is left is loaded off the UI thread once the page that made the registry has drawn, and built then
/// (<see cref="Arrived"/>) — the folder viewlets and This PC's rows among it — so the first page opens on what this feature holds
/// itself. One already loaded is built at once, for nothing.
/// </para>
/// <para>
/// One per workspace runtime (<see cref="FeatureServiceAttribute"/>): every file-browser tab, the object handler and the
/// ribbon pins of that runtime take it by constructor, so they hold the same action instances. The actions it builds get
/// the runtime's <see cref="FileOperationQueue"/> and <see cref="FileCompanions"/> the same way.
/// </para>
/// </summary>
[FeatureService]
public sealed class FileSystemFeatureRegistry
{
    private readonly IShellServices _shell;
    private readonly IAIService _ai;
    private readonly IReadOnlyDictionary<Type, IFeatureConfig> _configs;

    /// <summary>The runtime's copy, move and delete queue — handed to every action that asks for it, or for an
    /// <see cref="IFileOperationHost"/> to show its long work in.</summary>
    private readonly FileOperationQueue _operations;

    /// <summary>The companion files the runtime's features declare — handed to every action that asks for them.</summary>
    private readonly FileCompanions _companions;

    private readonly Extensions<IFileAction>            _fileActions;
    private readonly Extensions<IFolderAction>          _folderActions;
    private readonly Extensions<IFileCreateAction>      _fileCreateActions;
    private readonly Extensions<IFileCreateWithOptions> _fileCreateWithOptions;
    private readonly Extensions<IFolderViewlet>         _folderViewlets;
    private readonly Extensions<IThisPcItemProvider>    _thisPcProviders;

    /// <summary>Mount ids this registry has registered, so a location that disappears from a provider
    /// takes its mount with it. Guarded by <see cref="_cacheLock"/>.</summary>
    private readonly HashSet<string> _ownedMounts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The runtime's file system — handed to every action that asks for one, and where mounts are published
    /// (a mount is process-wide, so every window browses the same namespace).</summary>
    public IVirtualFileSystem Vfs { get; }

    private readonly Dictionary<Type, object> _cache = new();
    private readonly object _cacheLock = new();

    private readonly IReadOnlyList<string> _allExperiences;

    private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FileSystemFeatureRegistry(
        IShellServices shell, IAIService ai,
        IReadOnlyDictionary<Type, IFeatureConfig> configs, IVirtualFileSystem vfs,
        FileOperationQueue operations, FileCompanions companions, IDiscoveredTypes discovered)
    {
        _shell = shell;
        _ai = ai;
        _configs = configs;
        Vfs = vfs;
        _operations = operations;
        _companions = companions;

        // Only cache types whose instances are equivalent per (IShellServices, IAIService). Dynamic types (ShellVerbAction,
        // FolderActionAdapter) are excluded; they are reached via GetReinitParams/Rehydrate or FindFileAction fallbacks.
        static bool Cacheable(IDiscoveredType type) => type.Implements(typeof(ICacheable));

        _folderViewlets        = new(this, discovered.Implementing<IFolderViewlet>());
        _fileActions           = new(this, [.. discovered.Implementing<IFileAction>().Where(Cacheable)]);
        _folderActions         = new(this, [.. discovered.Implementing<IFolderAction>().Where(Cacheable)]);
        _fileCreateActions     = new(this, [.. discovered.Implementing<IFileCreateAction>().Where(Cacheable)]);
        _fileCreateWithOptions = new(this, [.. discovered.Implementing<IFileCreateWithOptions>().Where(Cacheable)]);

        // No ICacheable filter: a provider is inherently one-per-shell, and the SAME instance must be
        // handed out every time or the Changed subscription the browser holds would be on a dead object.
        // The volumes are This PC's own rows, offered whatever the catalog holds; every other provider is discovered.
        var drives = typeof(DriveThisPcProvider).FullName;
        _thisPcProviders = new(this, [.. discovered.Implementing<IThisPcItemProvider>().Where(type => type.TypeName != drives)],
                               first: typeof(DriveThisPcProvider));

        // Read from the index: what the File Type Actions list names, with no action loaded.
        _allExperiences = _fileActions.Discovered
            .Select(type => type.ExperienceId)
            .Where(id => !string.IsNullOrEmpty(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList()!;

        // Mounts must exist before anything navigates: a restored session can hand NavigateTo a ::mount path, and every browser
        // takes this registry by constructor, so it is built ahead of it. The providers built now publish theirs now; a path into
        // a place one still to come publishes waits for it (WaitsForPlaces, EnsureAllPlacesAsync).
        foreach (var provider in ThisPcItemProviders) provider.Changed += SyncMounts;
        SyncMounts();

        if (AllBuilt) _arrived.TrySetResult();
        else
        {
            // A timer at background priority comes due after the frame that shows the page: what is left loads then, off the UI
            // thread, rather than with the page.
            var afterDrawing = shell.CreateUiDelay(TimeSpan.Zero, () => _ = BuildTheRestAsync());
            afterDrawing.Start();
        }
    }

    // ── Typed accessors ──────────────────────────────────────────────────

    /// <summary>Every file action, each built now if it was not already — for what lists them all (the Define-New wizard). A
    /// selection asks for those it can take (<see cref="PrepareFileActionsAsync"/>, then <see cref="BuiltFileActions"/>).</summary>
    public IReadOnlyList<IFileAction> FileActions => _fileActions.BuildAll();

    /// <summary>Every folder action, each built now if it was not already.</summary>
    public IReadOnlyList<IFolderAction> FolderActions => _folderActions.BuildAll();

    /// <summary>The file actions built so far, in the order they were built — only ever added to, so an index into a snapshot of
    /// it names the same action later, on any thread.</summary>
    public IReadOnlyList<IFileAction> BuiltFileActions => _fileActions.Built;

    /// <summary>The folder actions built so far, in the order they were built — only ever added to.</summary>
    public IReadOnlyList<IFolderAction> BuiltFolderActions => _folderActions.Built;

    /// <summary>Every kind of new item, each built now if it was not already — the New picker, as it opens.</summary>
    public IReadOnlyList<IFileCreateAction> FileCreateActions => _fileCreateActions.BuildAll();

    /// <summary>Every kind of new item that asks for options first, each built now if it was not already.</summary>
    public IReadOnlyList<IFileCreateWithOptions> FileCreateWithOptions => _fileCreateWithOptions.BuildAll();

    /// <summary>The folder viewlets built so far: those of a feature already loaded, and the rest once they have
    /// <see cref="Arrived"/>.</summary>
    public IReadOnlyList<IFolderViewlet> FolderViewlets => _folderViewlets.Built;

    /// <summary>The This PC row contributors built so far, the volumes first: the rest come with <see cref="Arrived"/>. Instances
    /// are cached, so the object returned here is the one the browser subscribes to and the one <see cref="SyncMounts"/> reads.</summary>
    public IReadOnlyList<IThisPcItemProvider> ThisPcItemProviders => _thisPcProviders.Built;

    public IReadOnlyList<string> AllExperiences => _allExperiences;

    /// <summary>Completes on the UI thread once every extension the features offer is built — at once when each was loaded
    /// already, otherwise shortly after the page has drawn. What shows extensions as they come (the viewlets, This PC, the
    /// strip) looks again then.</summary>
    public Task Arrived => _arrived.Task;

    /// <summary>Whether This PC still has rows to come: places a feature offers, while its assembly loads.</summary>
    public bool IsLookingForPlaces => !_thisPcProviders.AllBuilt;

    private bool AllBuilt =>
        _fileActions.AllBuilt && _folderActions.AllBuilt && _fileCreateActions.AllBuilt && _fileCreateWithOptions.AllBuilt
        && _folderViewlets.AllBuilt && _thisPcProviders.AllBuilt;

    // ── Building what a moment needs ────────────────────────────────────────

    /// <summary>
    /// Builds the file actions of <paramref name="experiences"/> — what a selection's files map to — loading their features off the
    /// calling thread first. An action whose experience the index does not know is built too, since only it can say. Call it on
    /// the UI thread, which the actions are built on.
    /// </summary>
    public async Task PrepareFileActionsAsync(IReadOnlySet<string> experiences)
    {
        bool Takes(IDiscoveredType type) => type.ExperienceId is not { } id || experiences.Contains(id);
        if (_fileActions.AllBuilt) return;
        await Task.Run(() => _fileActions.Load(Takes));
        _fileActions.Build(Takes);
    }

    /// <summary>As <see cref="PrepareFileActionsAsync"/>, loading on the calling thread — for an answer due at once (a menu).</summary>
    public void PrepareFileActions(IReadOnlySet<string> experiences) =>
        _fileActions.Build(type => type.ExperienceId is not { } id || experiences.Contains(id));

    /// <summary>Builds every folder action — which a folder takes is for each to say — loading their features off the calling
    /// thread first. Call it on the UI thread.</summary>
    public async Task PrepareFolderActionsAsync()
    {
        if (_folderActions.AllBuilt) return;
        await Task.Run(() => _folderActions.Load(_ => true));
        _folderActions.BuildAll();
    }

    /// <summary>As <see cref="PrepareFolderActionsAsync"/>, loading on the calling thread.</summary>
    public void PrepareFolderActions() => _folderActions.BuildAll();

    /// <summary>Whether opening <paramref name="path"/> waits for This PC's places to come: it names a mount no place built so far
    /// has published, which one still to come may.</summary>
    public bool WaitsForPlaces(string path) =>
        IsLookingForPlaces && path.StartsWith("::", StringComparison.Ordinal) && Vfs.TryResolveReal(path) is null;

    /// <summary>Builds every This PC contributor and publishes their mounts — for a path into a place one of them publishes.
    /// Call it on the UI thread.</summary>
    public async Task EnsureAllPlacesAsync()
    {
        if (_thisPcProviders.AllBuilt) return;
        await Task.Run(() => _thisPcProviders.Load(_ => true));
        TakePlaces(_thisPcProviders.Build(_ => true));
    }

    /// <summary>Loads every extension still to come off the UI thread, then builds them on it.</summary>
    private async Task BuildTheRestAsync()
    {
        // A feature that cannot be loaded is passed over (Resolve answers null for it): it must not keep the rest from coming.
        await Task.Run(() =>
        {
            _folderViewlets.Load(_ => true);
            _thisPcProviders.Load(_ => true);
            _fileActions.Load(_ => true);
            _folderActions.Load(_ => true);
            _fileCreateActions.Load(_ => true);
            _fileCreateWithOptions.Load(_ => true);
        }).ConfigureAwait(false);

        await _shell.RunOnUiAsync(() =>
        {
            _folderViewlets.BuildAll();
            TakePlaces(_thisPcProviders.Build(_ => true));
            _fileActions.BuildAll();
            _folderActions.BuildAll();
            _fileCreateActions.BuildAll();
            _fileCreateWithOptions.BuildAll();
            _arrived.TrySetResult();
        });
    }

    /// <summary>Follows the places of providers just built, and publishes their mounts.</summary>
    private void TakePlaces(IReadOnlyList<IThisPcItemProvider> built)
    {
        if (built.Count == 0) return;
        foreach (var provider in built) provider.Changed += SyncMounts;
        SyncMounts();
    }

    // ── Mounts ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Publishes a pass-through mount for every local-path row the providers offer, and withdraws any
    /// this registry previously published that no longer appears. Registration is idempotent by id, so
    /// calling this repeatedly — and from more than one window — is free and raises no spurious change
    /// events. Safe to call from any thread.
    /// </summary>
    public void SyncMounts()
    {
        var wanted = new Dictionary<string, VirtualMount>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in ThisPcItemProviders)
        {
            IReadOnlyList<ThisPcItem> items;
            try { items = provider.GetItems() ?? []; }
            catch { continue; }   // one broken provider must not unmount everyone else's locations

            foreach (var item in items)
            {
                if (item is null || item.Backing != ThisPcItemBacking.LocalPath) continue;
                if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.TargetPath)) continue;
                wanted.TryAdd(item.Id, new VirtualMount(item.Id, item.Label, item.TargetPath));
            }
        }

        lock (_cacheLock)
        {
            foreach (var stale in _ownedMounts.Where(id => !wanted.ContainsKey(id)).ToList())
            {
                Vfs.UnregisterMount(stale);
                _ownedMounts.Remove(stale);
            }
            foreach (var (id, mount) in wanted)
            {
                try { Vfs.RegisterMount(mount); _ownedMounts.Add(id); }
                catch (ArgumentException) { /* a provider offered an id that can't be a path segment */ }
            }
        }
    }

    // ── Instantiation (no WorkContext) ───────────────────────────────────

    private object? Instantiate(Type targetType)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(targetType, out var cached)) return cached;

            foreach (var ctor in targetType.GetConstructors()
                                           .OrderByDescending(c => c.GetParameters().Length))
            {
                var args = TryResolveArgs(ctor);
                if (args is null) continue;
                try
                {
                    var instance = ctor.Invoke(args);
                    _cache[targetType] = instance;
                    return instance;
                }
                catch { }
            }
            return null;
        }
    }

    private object?[]? TryResolveArgs(ConstructorInfo ctor)
    {
        var parms = ctor.GetParameters();
        var args = new object?[parms.Length];
        for (int i = 0; i < parms.Length; i++)
        {
            var pt = parms[i].ParameterType;
            if (typeof(IShellServices).IsAssignableFrom(pt))
                args[i] = _shell;
            else if (typeof(IAIService).IsAssignableFrom(pt))
                args[i] = _ai;
            else if (pt == typeof(IVirtualFileSystem))
                args[i] = Vfs;
            else if (pt == typeof(ILocationDirectory) && Vfs is ILocationDirectory locations)
                args[i] = locations;   // the runtime's file system lists its locations; a bare one has none to list
            else if (pt == typeof(FileOperationQueue) || pt == typeof(IFileOperationHost))
                // The file browser is what shows a progress row, so it is what supplies one to the actions it
                // builds — as the queue itself, or as the host. An action that asks for this outside a browser
                // simply does not get one.
                args[i] = _operations;
            else if (pt == typeof(FileCompanions))
                args[i] = _companions;
            else if (_configs.TryGetValue(pt, out var cfg))
                args[i] = cfg;
            else if (parms[i].IsOptional)
                args[i] = Type.Missing;
            else
                return null;
        }
        return args;
    }

    // ── FindFileAction (rehydration for non-cacheable / ribbon-pinned actions) ──

    /// <summary>
    /// Finds an <see cref="IFileAction"/> by its concrete type's full or short name, building it — and loading its feature — if
    /// it was not built yet.
    /// If that misses and <paramref name="reinitParams"/>
    /// is supplied, locates the type and invokes its
    /// <c>public static IFileAction Rehydrate(Dictionary&lt;string,string&gt;, IVirtualFileSystem)</c>
    /// factory — the pattern runtime-constructed types (e.g. <c>ShellVerbAction</c>) use — with this registry's
    /// file system, so a rebuilt action reaches the workspace's locations as the one it was pinned from did.
    /// </summary>
    public IFileAction? FindFileAction(string typeName, Dictionary<string, string>? reinitParams = null)
    {
        static bool Named(IDiscoveredType type, string name) =>
            type.TypeName == name || type.TypeName.EndsWith("." + name, StringComparison.Ordinal);

        _fileActions.Build(type => Named(type, typeName));
        var singleton = BuiltFileActions.FirstOrDefault(a =>
            a.GetType().FullName == typeName || a.GetType().Name == typeName);
        if (singleton is not null) return singleton;

        // FolderActionAdapter: non-cacheable wrapper whose inner type is stored in reinit params.
        if ((typeName == typeof(FolderActionAdapter).FullName || typeName == nameof(FolderActionAdapter)) &&
            reinitParams?.TryGetValue("innerType", out var innerTypeName) == true &&
            innerTypeName is not null)
        {
            _folderActions.Build(type => Named(type, innerTypeName));
            var inner = BuiltFolderActions.FirstOrDefault(a =>
                a.GetType().FullName == innerTypeName || a.GetType().Name == innerTypeName);
            return inner is not null ? new FolderActionAdapter(inner) : null;
        }

        if (reinitParams is null) return null;

        // The runtime-constructed types live in this feature, which is loaded.
        var type = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType(typeName, throwOnError: false, ignoreCase: false))
            .FirstOrDefault(t => t is not null);
        if (type is null) return null;

        var factory = type.GetMethod(
            "Rehydrate",
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            types: [typeof(Dictionary<string, string>), typeof(IVirtualFileSystem)],
            modifiers: null);
        if (factory is null) return null;

        try { return factory.Invoke(null, [reinitParams, Vfs]) as IFileAction; }
        catch { return null; }
    }

    // ── One contract's extensions ────────────────────────────────────────────

    /// <summary>
    /// One contract's extensions: every one the index names, and those built so far — in the order they were built, and only
    /// ever added to, so an index into a snapshot taken on the UI thread names the same extension later on any thread. Loading
    /// (<see cref="Load"/>) may run on any thread; building, which makes the instances, runs on the UI thread as it always has.
    /// </summary>
    private sealed class Extensions<T> where T : class
    {
        private readonly FileSystemFeatureRegistry _owner;

        /// <summary>Those named but not built yet. Guarded by the owner's cache lock.</summary>
        private readonly List<IDiscoveredType> _waiting;

        private T[] _built = [];

        public Extensions(FileSystemFeatureRegistry owner, IReadOnlyList<IDiscoveredType> discovered, Type? first = null)
        {
            _owner     = owner;
            Discovered = discovered;
            _waiting   = [.. discovered];
            if (first is not null && owner.Instantiate(first) is T made) _built = [made];
            // One whose feature is loaded already costs nothing to build.
            Build(type => type.IsLoaded);
        }

        public IReadOnlyList<IDiscoveredType> Discovered { get; }

        public IReadOnlyList<T> Built => Volatile.Read(ref _built);

        public bool AllBuilt { get { lock (_owner._cacheLock) return _waiting.Count == 0; } }

        /// <summary>Loads the features of those <paramref name="match"/> picks, building nothing. Safe on any thread.</summary>
        public void Load(Func<IDiscoveredType, bool> match)
        {
            List<IDiscoveredType> waiting;
            lock (_owner._cacheLock) waiting = [.. _waiting.Where(match)];
            foreach (var type in waiting) type.Resolve();
        }

        /// <summary>Builds those <paramref name="match"/> picks, loading any whose feature is not loaded yet; returns those it
        /// built.</summary>
        public IReadOnlyList<T> Build(Func<IDiscoveredType, bool> match)
        {
            List<T> made = [];
            lock (_owner._cacheLock)
            {
                for (var i = 0; i < _waiting.Count;)
                {
                    var type = _waiting[i];
                    if (!match(type)) { i++; continue; }
                    _waiting.RemoveAt(i);
                    if (type.Resolve() is { } resolved && _owner.Instantiate(resolved) is T instance) made.Add(instance);
                }
                if (made.Count > 0) Volatile.Write(ref _built, [.. _built, .. made]);
            }
            return made;
        }

        /// <summary>Builds every one not built yet, and returns them all.</summary>
        public IReadOnlyList<T> BuildAll()
        {
            Build(_ => true);
            return Built;
        }
    }
}
