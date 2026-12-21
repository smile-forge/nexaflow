using Microsoft.Extensions.Logging;
using Nexaflow.AiHost.Provisioning;
using Nexaflow.Providers.Common;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace Nexaflow.Session;

/// <summary>
/// Loads LLM provider plugin assemblies at runtime and records the provider/config TYPES they
/// expose. Provider assemblies are never referenced at compile time; they are discovered and
/// loaded by file name so that new providers can be dropped alongside the executable.
/// <para>
/// Live provider instances are deduplicated process-wide and ref-counted by <see cref="AcquireProviderSet"/>
/// / <see cref="ReleaseProviderSet"/>. There are two kinds:
/// <list type="bullet">
/// <item><b>Capability</b> — one per (provider type + config payload), model-agnostic, used only to
/// enumerate models for the options UI.</item>
/// <item><b>Execution</b> — one per (provider type + config payload + model), bound to that model via
/// an injected <see cref="ProviderModel"/>. Each ability-grid assignment maps to one of these. Creating
/// one loads nothing: an instance whose model stays loaded is followed by the <see cref="ModelResidency"/>,
/// which loads it ahead when its policy says so and lets it go once it stands idle. An execution instance
/// is <see cref="IAiProvider.CooldownAsync">cooled</see> when its last ref drops, so a model never outlives
/// its instance.</item>
/// </list>
/// </para>
/// Provider <em>configs</em> live on the owning <see cref="Models.Workspace"/>.
/// </summary>
public sealed class ProviderManager
{
    private readonly IBackgroundActivityManager? _activityManager;
    private readonly IModelAssetStore?           _assets;
    private readonly ModelResidency?             _residency;
    private readonly IReadOnlyList<object>       _services;
    private readonly ConfigManager               _config;

    private readonly ILogger<ProviderManager> _log;
    private readonly HashSet<string>          _loadedAssemblies = [];
    private readonly List<AssemblyDescriptor> _descriptors      = [];

    // ── Global ref-counted provider instance pool ─────────────────────────────
    private sealed class PoolEntry
    {
        public required IAiProvider  Provider;
        public required string       AssemblyFile;
        /// <summary>The bound model, or empty for a model-agnostic capability instance.</summary>
        public required string       Model;
        public int                   RefCount;
    }
    private readonly Dictionary<string, PoolEntry> _pool = [];
    private readonly object _poolLock = new();

    private static readonly JsonSerializerOptions _keyOpts = new() { WriteIndented = false };

    /// <summary>The provider/config types found in one loaded plugin assembly.</summary>
    private sealed record AssemblyDescriptor(
        string                                             FileName,
        IReadOnlyList<Type>                                ConfigTypes,
        IReadOnlyList<(Type Type, ConstructorInfo Ctor)>  Providers);

    /// <summary>The session's provider pool, holding what a provider may take in its constructor.</summary>
    /// <param name="config">The session's configuration, which a workspace's provider configs are read through.</param>
    /// <param name="activityManager">The session's background tasks, which a provider reports its slow work to; null where none
    /// is kept.</param>
    /// <param name="assets">The files local models need; null where the session keeps none.</param>
    /// <param name="residency">Which of the pool's models stay loaded; null where none is loaded ahead.</param>
    /// <param name="services">App-wide services a provider may take in its constructor, matched by type — the AI host,
    /// the machine's compute hardware.</param>
    /// <param name="log">Where the pool says which configured provider assemblies are not installed.</param>
    public ProviderManager(ConfigManager config, IBackgroundActivityManager? activityManager, IModelAssetStore? assets,
                           ModelResidency? residency, IReadOnlyList<object> services, ILogger<ProviderManager> log)
    {
        _config          = config;
        _activityManager = activityManager;
        _assets          = assets;
        _residency       = residency;
        _services        = services;
        _log             = log;
    }

    /// <summary>Which of the pool's models stay loaded; null where none is loaded ahead.</summary>
    public ModelResidency? Residency => _residency;

    /// <summary>The files local models need; null where the session keeps none.</summary>
    public IModelAssetStore? Assets => _assets;

    /// <summary>The session's background tasks; null where none is kept.</summary>
    public IBackgroundActivityManager? ActivityManager => _activityManager;

    /// <summary>An app-wide service the pool was made with, or null.</summary>
    public T? Service<T>() where T : class =>
        _services.OfType<T>().FirstOrDefault() ?? MadeService(typeof(T)) as T;

    /// <summary>Every app-wide service of <typeparamref name="T"/> — each tool on this machine, say.</summary>
    public IReadOnlyList<T> Services<T>() where T : class =>
        [.. _services.OfType<T>(), .. _services.OfType<IMadeOnRequest>().Where(m => typeof(T).IsAssignableFrom(m.Made)).Select(m => (T)m.Value)];

    /// <summary>The service of <paramref name="type"/> among those made on request (<see cref="MadeOnRequest{T}"/>), made now if it was
    /// not yet; null where none makes one.</summary>
    private object? MadeService(Type type) =>
        _services.OfType<IMadeOnRequest>().FirstOrDefault(m => type.IsAssignableFrom(m.Made))?.Value;

    /// <summary>Whether the loaded provider assembly <paramref name="assemblyFileName"/> defines no config — its providers
    /// need nothing set to be used. False for an assembly not loaded.</summary>
    public bool TakesNoConfig(string assemblyFileName)
        => _descriptors.FirstOrDefault(d => string.Equals(d.FileName, assemblyFileName, StringComparison.OrdinalIgnoreCase)) is { ConfigTypes.Count: 0 };

    /// <summary>
    /// Loads only the assemblies listed in <paramref name="assemblyFileNames"/>.
    /// Called at startup with the union of assembly file names from all workspaces' AiConfigs.
    /// </summary>
    public void LoadConfigured(IEnumerable<string> assemblyFileNames)
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        foreach (var fileName in assemblyFileNames.Where(f => !string.IsNullOrEmpty(f)).Distinct())
        {
            var path = Path.Combine(baseDir, fileName);
            if (File.Exists(path))
                LoadAssembly(path);
            else
                _log.LogInformation("providers: {File} is configured but not installed; its columns have no provider", fileName);
        }
    }

    /// <summary>
    /// Scans the application directory for all <c>Nexaflow.Providers.*.dll</c> files and loads
    /// any that have not been loaded yet. Called when the AI options panel is opened.
    /// </summary>
    public void DiscoverAll()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        foreach (var path in Directory.GetFiles(baseDir, "Nexaflow.Providers.*.dll"))
            LoadAssembly(path);   // self-dedups under the pool lock
    }

    /// <summary>
    /// Instantiates each discovered config type and loads it from <paramref name="dir"/>, returning
    /// one config instance per type. These live on the owning <see cref="Models.Workspace"/> and are
    /// shared by all its Workspaces. Providers in assemblies not yet loaded are absent (call
    /// <see cref="DiscoverAll"/> first to include them).
    /// </summary>
    public IReadOnlyList<IProviderConfig> LoadProviderConfigs(string dir)
    {
        var configs = new List<IProviderConfig>();
        List<AssemblyDescriptor> descriptors;
        lock (_poolLock) descriptors = [.. _descriptors];
        foreach (var desc in descriptors)
            foreach (var ct in desc.ConfigTypes)
            {
                var cfg = (IProviderConfig)Activator.CreateInstance(ct)!;
                _config.LoadFrom(dir, cfg, cfg.ConfigName);
                configs.Add(cfg);
            }
        return configs;
    }

    /// <summary>
    /// Acquires the live provider instances for a Workspace: a model-agnostic <b>capability</b> instance
    /// per discovered provider type (for the options UI's model enumeration), plus one model-bound
    /// <b>execution</b> instance per assigned <paramref name="columns"/> entry. All are deduplicated
    /// process-wide and ref-counted; an execution instance created here for the first time is warmed up.
    /// Acquire the fresh set BEFORE releasing the old one so unchanged instances never drop to zero refs.
    /// Call <see cref="ReleaseProviderSet"/> when the Workspace is reconfigured or disposed.
    /// </summary>
    public ProviderSet AcquireProviderSet(
        IReadOnlyList<IProviderConfig> workspaceConfigs,
        IReadOnlyList<ProviderModelPair> columns)
    {
        var capability  = new List<IAiProvider>();
        var execution   = new Dictionary<string, IAiProvider>();
        var assemblyMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var poolKeys    = new List<string>();

        // (provider Name, kind) → the type/ctor that produced its capability instance, so columns can be mapped
        // to the right provider type to build an execution instance from — one backend ships a type per kind.
        var byName = new Dictionary<string, (ConstructorInfo Ctor, string ConfigKey, string AssemblyFile)>(
            StringComparer.OrdinalIgnoreCase);
        static string NameKind(string name, ModelKind kind) => $"{name}|{kind}";

        lock (_poolLock)
        {
            // 1. Capability instance per provider type (model unbound).
            foreach (var desc in _descriptors)
                foreach (var (type, ctor) in desc.Providers)
                {
                    var cfgKey = ConfigKey(ctor, workspaceConfigs);
                    var key    = $"{type.FullName}|cap|{cfgKey}";
                    if (TryAcquire(key, ctor, workspaceConfigs, model: "", desc.FileName) is not { } entry) continue;

                    capability.Add(entry.Provider);
                    assemblyMap[entry.Provider.Name] = desc.FileName;
                    foreach (var kind in ModelKinds.Of(type))
                        byName[NameKind(entry.Provider.Name, kind)] = (ctor, cfgKey, desc.FileName);
                    poolKeys.Add(key);
                }

            // 2. Execution instance per assigned (provider, model) column.
            foreach (var col in columns)
            {
                if (string.IsNullOrEmpty(col.Model)) continue;
                if (!byName.TryGetValue(NameKind(col.ProviderName, col.Kind), out var t)) continue;   // provider not available

                var key   = $"{t.Ctor.DeclaringType!.FullName}|exec|{col.Model}|{t.ConfigKey}";
                if (TryAcquire(key, t.Ctor, workspaceConfigs, col.Model, t.AssemblyFile) is not { } entry) continue;

                execution[col.Id] = entry.Provider;
                poolKeys.Add(key);
            }
        }

        return new ProviderSet(capability, execution, workspaceConfigs, assemblyMap, poolKeys);
    }

    /// <summary>
    /// <see cref="Acquire"/>, or null when the provider cannot be built — what it is given is not what it needs, or it throws:
    /// recorded, and passed over, so one provider that cannot be built does not keep a workspace from its others.
    /// </summary>
    private PoolEntry? TryAcquire(string key, ConstructorInfo ctor, IReadOnlyList<IProviderConfig> configs, string model, string assemblyFile)
    {
        try { return Acquire(key, ctor, configs, model, assemblyFile); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogWarning(ex, "building the provider {Provider} from {Assembly}", ctor.DeclaringType?.FullName, assemblyFile);
            return null;
        }
    }

    /// <summary>Gets or creates a pooled instance for <paramref name="key"/>, incrementing its ref-count.
    /// A newly-created model-bound (execution) instance is queued for warm-up. Caller holds the lock.</summary>
    private PoolEntry Acquire(
        string key, ConstructorInfo ctor, IReadOnlyList<IProviderConfig> configs,
        string model, string assemblyFile)
    {
        if (!_pool.TryGetValue(key, out var entry))
        {
            entry = new PoolEntry
            {
                Provider     = Instantiate(ctor, configs, model),
                AssemblyFile = assemblyFile,
                Model        = model
            };
            _pool[key] = entry;
            if (!string.IsNullOrEmpty(model)) _residency?.Track(entry.Provider, $"{entry.Provider.Name}/{model}");
        }
        entry.RefCount++;
        return entry;
    }

    /// <summary>Builds a provider, injecting the activity manager, the model asset store, the bound
    /// <see cref="ProviderModel"/>, and any config the constructor declares (matched by type).</summary>
    private IAiProvider Instantiate(ConstructorInfo ctor, IReadOnlyList<IProviderConfig> configs, string model)
    {
        var args = ctor.GetParameters().Select(p =>
            typeof(IBackgroundActivityManager).IsAssignableFrom(p.ParameterType) ? (object?)_activityManager
            : typeof(IModelAssetStore).IsAssignableFrom(p.ParameterType)           ? _assets
            : p.ParameterType == typeof(ProviderModel)                           ? new ProviderModel(model)
            : _services.FirstOrDefault(p.ParameterType.IsInstanceOfType)
              ?? MadeService(p.ParameterType)
              ?? configs.FirstOrDefault(c => c.GetType() == p.ParameterType))
            .ToArray();
        return (IAiProvider)ctor.Invoke(args);
    }

    /// <summary>Stable key fragment for the configs feeding a provider's constructor (model-independent).</summary>
    private static string ConfigKey(ConstructorInfo ctor, IReadOnlyList<IProviderConfig> configs)
    {
        var feeding = ctor.GetParameters()
            .Select(p => configs.FirstOrDefault(c => c.GetType() == p.ParameterType))
            .Where(c => c is not null)
            .OrderBy(c => c!.GetType().FullName, StringComparer.Ordinal);
        return string.Join("|", feeding.Select(c => JsonSerializer.Serialize(c, c!.GetType(), _keyOpts)));
    }

    /// <summary>
    /// Releases the pool references held by <paramref name="set"/>. Any instance whose ref-count reaches
    /// zero is removed and torn down — a model-bound execution instance is cooled down first (so its
    /// model is unloaded from the backend) and then disposed, covering both <see cref="IDisposable"/>
    /// and <see cref="IAsyncDisposable"/>-only providers (e.g. Aria). Teardown runs outside the pool
    /// lock; it may do IO.
    /// </summary>
    public void ReleaseProviderSet(ProviderSet? set)
    {
        if (set is null) return;
        var toRelease = new List<PoolEntry>();
        lock (_poolLock)
        {
            if (set.Released) return;
            set.Released = true;
            foreach (var key in set.PoolKeys)
            {
                if (!_pool.TryGetValue(key, out var entry)) continue;
                if (--entry.RefCount > 0) continue;
                _pool.Remove(key);
                toRelease.Add(entry);
            }
        }
        foreach (var entry in toRelease) _ = TearDownSafe(entry);
    }

    /// <summary>Cool-then-dispose for an instance leaving the pool. Best-effort; never throws.</summary>
    private async Task TearDownSafe(PoolEntry entry)
    {
        _residency?.Forget(entry.Provider);
        try
        {
            if (!string.IsNullOrEmpty(entry.Model)) await entry.Provider.CooldownAsync();
        }
        catch { /* cooldown is best-effort; providers must not throw */ }
        try
        {
            if (entry.Provider is IAsyncDisposable ad) await ad.DisposeAsync();
            else (entry.Provider as IDisposable)?.Dispose();
        }
        catch { /* dispose is best-effort */ }
    }

    internal void LoadAssembly(string assemblyPath)
    {
        // _loadedAssemblies/_descriptors are read under _poolLock by AcquireProviderSet and the
        // snapshot readers; mutate them under the same lock. Load/reflection under the lock is fine —
        // this path runs only at startup and when the AI options panel opens, and never re-enters.
        lock (_poolLock)
        {
            var fileName = Path.GetFileName(assemblyPath);
            if (!_loadedAssemblies.Add(fileName)) return;

            // A provider built for another OS is passed over before anything of it is loaded, as the feature catalog does.
            var platforms = AssemblyPlatforms.Read(assemblyPath);
            if (!platforms.FitsThisMachine())
            {
                _log.LogInformation("providers: {File} is for {Platforms}, not this machine; not loaded", fileName, platforms);
                return;
            }

            var asm = Assembly.LoadFrom(assemblyPath);

            var configTypes = asm.GetTypes()
                .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IProviderConfig).IsAssignableFrom(t))
                .ToList();

            var providerTypes = asm.GetTypes()
                .Where(t => !t.IsAbstract && !t.IsInterface && ModelKinds.Of(t).Count > 0)
                .Select(t => (Type: t, Ctor: t.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First()))
                .ToList();

            _descriptors.Add(new AssemblyDescriptor(fileName, configTypes, providerTypes));
        }
    }
}
