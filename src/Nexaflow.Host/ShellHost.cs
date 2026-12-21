using Microsoft.Extensions.Logging;
using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Provisioning;
using Nexaflow.Features.Common;

using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Providers.AiHost;
using Nexaflow.Localization;
using System.IO;
using Nexaflow.Interaction;
using Nexaflow.Media.Audio;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Features.Common.Help;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.IO.Native;
using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Windows;

namespace Nexaflow.Host;

/// <summary>How this launch asks the session to start.</summary>
/// <param name="Folders">Where the session keeps its configuration, and what stays on this machine alone.</param>
/// <param name="Reset">"Reset Config" relaunched the app: the app-data directory is wiped before anything reads it.</param>
/// <param name="UiTest">A UI journey drives the app: every feature is activated up front, and nothing is downloaded.</param>
/// <param name="Logging">The process's logs, made by the app before the session: what the session logs to, and hands each service
/// it makes a logger from.</param>
public sealed record ShellHostOptions(AppDataFolders Folders, string Version, bool Reset, bool UiTest, ShellLogging Logging);

/// <summary>What the UI toolkit the shell runs on gives the session: the pieces only it can make.</summary>
/// <param name="Ui">The thread the windows run on.</param>
/// <param name="Clipboard">The system clipboard.</param>
/// <param name="Pickers">The shell's file and folder pickers.</param>
/// <param name="Themes">Folds the features' theme contributions into the theme applied.</param>
/// <param name="ViewMarker">The attribute the toolkit's views are marked with, naming the model type each draws as its first
/// argument: what the feature catalogue indexes views by.</param>
/// <param name="App">The app's own assembly: its page kinds, handlers and views, which the feature catalogue indexes beside the
/// features'.</param>
/// <param name="FenceDrawn">Whether a fenced markdown block of an info string is drawn as something other than its text — a
/// chart, a formula — by the toolkit's renderer: what a help page's searchable text leaves out.</param>
/// <param name="Framing">Fits a picture to the frame a video model starts its clip from, with the toolkit's imaging.</param>

/// <param name="Printing">Prints what a page offers to print, through the platform's print system.</param>
/// <param name="Diagrams">Lays out and paints a Mermaid diagram away from every window, as the platform measures and paints text —
/// what a figure read off a page and drawn again as a diagram is checked against.</param>

/// <param name="ApplyAppearance">Applies the shell settings that decide how windows look — theme, animations, text size — before
/// the first window is built and before any feature folds its theme into the one applied.</param>
/// <param name="Views">Makes the view each open page is drawn with, from the toolkit's views the feature catalogue marks as drawing
/// it; a page that could not be made is recorded in the logs, and drawn naming the session's missing components that may be why,
/// with the way to the About page that lists them all.</param>
public sealed record ShellPlatform(
    IUiThread Ui,
    IShellClipboard Clipboard,
    IFilePickers Pickers,
    IThemeHost Themes,
    Type ViewMarker,
    System.Reflection.Assembly App,
    Func<string?, bool> FenceDrawn,
    IPictureFitting Framing,
    IPrinting Printing,
    IDiagramPictures Diagrams,
    Action<ShellConfig> ApplyAppearance,
    Func<FeatureCatalog, ExternalDependencyRegistry, Action, ShellLogging, IPageViews> Views);

/// <summary>
/// The shell session: everything that lives as long as the process — from login when the app starts with Windows, otherwise
/// from the first window to the last — and is shared by every workspace that runs in it. The configuration, the AI host and
/// the models it holds, the provider pool, the feature catalogue, the file system's watches and busy folders, the locations
/// found on this machine; and the factory every <see cref="WorkspaceRuntime"/> is built by. Workspaces come and go inside it,
/// several at once, each with its own runtime.
/// <para>
/// It starts in three stages, so the first window waits for nothing it does not need: what the window needs (the
/// constructor), what follows the window's first frame (<see cref="FirstWindowDrawn"/>), and the background work that frame
/// would otherwise compete with (<see cref="StartBackground"/>, started once it has drawn, or at once by a start that shows no
/// window). It ends in the reverse order (<see cref="DisposeAsync"/>). It names no UI
/// toolkit: what only the toolkit can make comes in a <see cref="ShellPlatform"/>.
/// </para>
/// </summary>
public sealed class ShellHost : IAsyncDisposable
{
    /// <summary>How long ending waits for the runtimes' connections to close, the models to let go and the AI host to close.</summary>
    private static readonly TimeSpan RuntimesPatience  = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ResidencyPatience = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AiHostPatience    = TimeSpan.FromSeconds(6);

    private readonly ShellHostOptions _options;
    private readonly ILogger<ShellHost> _log;
    private readonly AiHostClient _aiHost;
    private readonly ModelResidency _residency;
    private readonly MadeOnRequest<CudaPackDownload> _cudaPack;
    private Task _firstDiscovery = Task.CompletedTask;
    private bool _ended;

    /// <summary>The thread the windows run on.</summary>
    public IUiThread Ui { get; }

    /// <summary>The session's background tasks: what the activity ticker shows, wherever a piece of slow work was started.</summary>
    public BackgroundActivityManager Activities { get; }

    /// <summary>The location backends — WSL, SFTP and the like — every feature's registered in as its assembly activates.</summary>
    public LocationProviderRegistry LocationProviders { get; } = new();

    /// <summary>The locations found on this machine, mounted in every workspace.</summary>
    public DiscoveredLocations Discovered { get; }

    /// <summary>The session's inbox: every window shows every message.</summary>
    public MessageCenter Inbox { get; }

    /// <summary>What this OS answers that .NET does not, made once as the session starts.</summary>
    public NativeSystem Native { get; }

    /// <summary>What each shell window is given of the session.</summary>
    public WindowServices Windows { get; }

    /// <summary>The session's file and folder watches, and its busy folders.</summary>
    public FolderActivity Folders { get; }

    /// <summary>Builds every workspace runtime, and ends those still running when the session ends.</summary>
    public WorkspaceRuntimeFactory RuntimeFactory { get; }

    /// <summary>The session's live workspaces: one runtime each, active or dormant.</summary>
    public WorkspaceRuntimes Workspaces { get; }

    /// <summary>The session's configuration: every config the session and its features register, and each workspace's own
    /// settings, read and written under this launch's folders.</summary>
    public ConfigManager Config { get; }

    /// <summary>The shell's own settings.</summary>
    public ShellConfig Shell { get; }

    /// <summary>This run against the one before: a first run, or the first since an update, until the setup that greets it is done.</summary>
    public AppRuns Runs { get; }

    /// <summary>The security settings: what the assistant may see of the desktop.</summary>
    public SecurityConfig Security { get; }

    /// <summary>Whether each workspace keeps a history of the pictures its models make, and how much of it.</summary>
    public GenerationHistoryConfig Generations { get; }

    /// <summary>The UI language: the installed packs, the active one, and the strings and help pages they hold.</summary>
    public LanguageManager Language { get; }

    /// <summary>The help pages, read through the language: the Help page shows them, and every runtime's assistant reads them.</summary>
    public HelpLibrary Help { get; }

    /// <summary>The third-party components the features declare, and what the last probe found of each.</summary>
    public ExternalDependencyRegistry Dependencies { get; }

    /// <summary>The view each open page is drawn with, kept while its tab is open, in whichever window.</summary>
    public IPageViews Views { get; }

    /// <summary>The feature catalogue: which feature type implements which contract, and the assemblies loaded as they are needed.</summary>
    public FeatureCatalog Catalog { get; }

    /// <summary>The feature system: builds each runtime's feature instances from the catalogue, and holds the features' global
    /// configs and the app-wide tools they are given.</summary>
    public FeatureManager Features { get; }

    /// <summary>The provider pool: the provider assemblies the workspaces name, and the instances every runtime acquires from it.</summary>
    public ProviderManager Providers { get; }

    /// <summary>The saved workspaces: the list the selector and the jump list show, and what adds, renames and deletes them.</summary>
    public WorkspaceManager SavedWorkspaces { get; }

    /// <summary>
    /// Opens the session up to what the first window needs: the configuration and the shell's settings, the AI host, the
    /// providers every workspace names, the workspace list, the feature catalogue and the runtime factory. Runs on the UI
    /// thread; a throw ends the launch.
    /// </summary>
    /// <param name="updates">Where this build stands against its newest release, which every window's About page shows.</param>
    public ShellHost(ShellHostOptions options, ShellPlatform platform, AppUpdates updates)
    {
        _options = options;
        var logs = options.Logging.Factory;
        _log     = logs.CreateLogger<ShellHost>();
        // What this OS answers, before anything lists a folder, draws an icon or reads a secret: IO.Common's process-wide parts are
        // bound to it here, and the rest is handed on below.
        Native = NativeSystem.ForThisMachine();
        Native.Bind();

        Ui       = platform.Ui;
        Activities = new BackgroundActivityManager(platform.Ui);
        Folders  = new FolderActivity(platform.Ui, Native.FolderChanges);
        Inbox    = new MessageCenter(platform.Ui);
        Discovered = new DiscoveredLocations(LocationProviders);

        // ── 0. The configuration — kept in this launch's folders, the single source of truth for every app-data path ──
        // "Reset Config" relaunch: wipe the directory now, in the fresh process, so no handle from the
        // old (exiting) instance is held. The empty dir then drives a clean first-run.
        if (options.Reset) DeleteDirectoryWithRetry(options.Folders.BaseDir);



        // A stored value that could not be read goes on record in the crash log, which writes into the same folders.
        Config = new ConfigManager(options.Folders.BaseDir, options.Folders.LocalDir, Native.Protector, Native.Secrets,
                                   logs.CreateLogger<ConfigManager>());
        // The feature catalogue's index is cached under the configuration.
        Catalog = new FeatureCatalog(Config.BaseDir, options.Version, platform.ViewMarker,
                                     [platform.App, typeof(FeatureCatalog).Assembly, typeof(AIService).Assembly], logs.CreateLogger<FeatureCatalog>());
        _log.StartupMilestone("Init.ConfigManager");

        // ── 1. Shell config ──────────────────────────────────────────────────
        Shell = new ShellConfig();
        Config.Register(Shell, Shell.ConfigName);
        Runs  = new AppRuns(Shell, Config, options.Version);

        // From here this session knows whether it keeps a safety log: what startup held so far is written out or dropped.
        options.Logging.Session.Apply(Shell.SafetyLogging);
        platform.ApplyAppearance(Shell);
        _log.StartupMilestone("Init.Theme");

        // The UI language: records the choice and points Str at it. Loads nothing - the first string or help page
        // asked for reads the pack (one resource-only assembly, once).
        Language = new LanguageManager(Path.Combine(AppContext.BaseDirectory, "Languages"), AssemblyLanguagePack.Load,
                                       logs.CreateLogger<LanguageManager>());
        Language.Select(Shell.Language);
        Str.Source = Language;
        // The help pages, read through the language: the Help feature is given them (once the feature system is made), for its page and
        // for the tools that read them on every page.
        var help = Help = new HelpLibrary(Language, platform.FenceDrawn);
        _log.StartupMilestone("Init.Language");

        Security = new SecurityConfig();
        Config.Register(Security, Security.ConfigName);
        Generations = new GenerationHistoryConfig();
        Config.Register(Generations, Generations.ConfigName);

        // ── 2. Workspaces config — must come before providers so we know which provider assemblies each workspace needs ──
        var wcConfig = new WorkspacesConfig();
        Config.Register(wcConfig, wcConfig.ConfigName);

        // A workcontexts.json that could not be read leaves the list defaulted to a single workspace,
        // which would strand every existing workspace's data — AI and provider config, ribbon, scratchpad
        // notes, conversations — in a folder nothing references any more. Rebuild the list from those
        // folders before the provider scan below, so the recovered workspaces' providers load too.
        var listUnreadable = Config.GetUnreadableConfigs()
            .Contains(wcConfig.ConfigName, StringComparer.OrdinalIgnoreCase);
        var recoveredWorkspaces = listUnreadable
            ? WorkspaceManager.RecoverWorkspacesFromDataFolders(wcConfig, Config)
            : [];

        // ── 3. The AI host, the local tools and the providers ────────────────
        // Model files live outside the roaming profile; the folder voice models were once kept in is adopted from.
        // A UI journey fetches nothing: a download is minutes of network the run cannot wait on or count on.
        // The AI host — the process models Nexaflow runs itself are loaded in — starts on the first request for one.
        // Where the host's models run is planned once for the machine, across every workspace's models.
        // Models on this machine are downloaded once each, app-wide, whichever workspace asks.
        // Which models are loaded ahead, and what they may hold, is this machine's to weigh: what it runs, what was used on it this week.
        var preloadConfig = (ModelPreloadConfig)Config.Register(new ModelPreloadConfig(), new ModelPreloadConfig().ConfigName);
        // What a host needs of the OS, where Nexaflow runs one: elsewhere the client is unreachable, and says why.
        IAiHostSystem? aiHostSystem = OperatingSystem.IsWindows() ? new WindowsAiHostSystem() : null;
        // The host this session starts: its own development copy, else the one the machine installed. About's row looks for the same one.
        string aiHostExecutable = AiHostInstall.ExecutablePath(aiHostSystem);
        _aiHost = StartAiHost(aiHostSystem, aiHostExecutable, preloadConfig.MemoryForModelsPercent, options.UiTest, options.Logging.Session, _log);
        // Joined to the machine's AI host service, the share of memory its models may hold is the service's, and Settings shows it so.
        Config.AddRulings(new AiHostSettingRulings(() => _aiHost.ServiceMemory));
        // The model store is the AI host's: it alone reads and fetches the files, and the app sees the store as the host describes it,
        // read the first time something asks what is here — which starts the host, so a workspace whose models all run elsewhere never
        // does — each file found there told of as it is read, as each that arrives later is.
        var assets = new AiHostModelStore(_aiHost);
        _ = FollowModelStoreAsync(assets);
        // The picture tools run in the same host, on the same plan of its GPUs, from the same store, as the owned models.
        var holds = new HostHolds(_aiHost);
        _residency = new ModelResidency(preloadConfig, new ModelUseHistory(Path.Combine(LocalAiFolder.Root(), "model-use.json")));
        // A host with nothing held in it closes after the same idle time a model is let go after.
        if (preloadConfig.IdleRelease is { } idle) _aiHost.RetireWhenIdle(idle, () => holds.HoldsModels);
        _log.StartupMilestone("Init.ModelStore");
        // This machine's graphics cards are probed when a model or tool that runs here first needs them.
        var hardware = new MadeOnRequest<MachineCards>(MachineCards.Probe);
        // A machine that had the CUDA pack gets this version's in place of it, in the background, without being asked again.
        _cudaPack = new MadeOnRequest<CudaPackDownload>(() => new CudaPackDownload(assets, () => assets.HadEarlierRuntimePack, hardware.Value, Activities));
        // Each tool builds what runs it — reading the catalog of what it runs, and the cards — the first time it is used.
        var pictureTools     = new PictureTools(() => new OwnedPictureTools(Activities, assets, _aiHost, holds, hardware.Value), assets, Activities);
        var pictureSelection = new PictureSelection(() => new OwnedPictureSelection(Activities, assets, _aiHost, holds, hardware.Value), assets, Activities);
        var pageReading      = new PageReading(() => new OwnedPageReading(Activities, assets, _aiHost, holds, hardware.Value), assets, Activities);
        var pictureErasing   = new PictureErasing(() => new OwnedPictureErasing(Activities, assets, _aiHost, holds, hardware.Value), assets, Activities);
        var sceneDepth       = new SceneDepthEstimation(() => new OwnedSceneDepth(Activities, assets, _aiHost, holds, hardware.Value), assets, Activities);
        // Not a feature's tool: the check Enhanced AI Protection Mode holds every picture made to, which Core runs itself.
        var pictureChecking  = new PictureChecking(() => new OwnedPictureChecking(Activities, assets, _aiHost, holds, hardware.Value, Native.Pictures), assets, Activities);
        Providers = new ProviderManager(Config, Activities, assets, _residency,
            [_aiHost, holds, hardware, Native.Pictures, Native.Video,
             new LocalModelDownloads(assets, Activities, UseLocalModel), _cudaPack, pictureTools, pictureSelection,
             pageReading, pictureErasing, sceneDepth, pictureChecking],
            logs.CreateLogger<ProviderManager>());
        _log.StartupMilestone("Init.LocalTools");

        // The components the features declare, and what Nexaflow's own models need, judged from the host's own reading of its
        // runtime. A page that could not be made names those missing, and offers the About page that lists them all.
        Dependencies = new ExternalDependencyRegistry(platform.Ui, Catalog, [new AiHostReading(holds, aiHostExecutable), Native.ComputeHardware]);
        Views = platform.Views(Catalog, Dependencies, ShowComponents, options.Logging);

        // No provider is loaded here: a workspace loads those its grid uses when they are first needed (Workspace.EnsureProvidersLoaded),
        // and every one only where every one is offered — its settings, its AI setup.

        // ── 4. Workspaces — the list ─────────────────────────────────────────
        SavedWorkspaces = new WorkspaceManager(wcConfig, Providers, Config, logs.CreateLogger<WorkspaceManager>());

        // Quarantine workspace data folders orphaned by an older build's version-bump config reset (before
        // forward-migration existed): the list is authoritative only when workcontexts.json actually
        // loaded — a defaulted (missing/unreadable) list would make every folder look orphaned, so gate on it.
        var listIsAuthoritative = !Config.GetDefaultedConfigs()
            .Contains(wcConfig.ConfigName, StringComparer.OrdinalIgnoreCase);
        SavedWorkspaces.QuarantineOrphanedDataFolders(listIsAuthoritative);

        // Persist the rebuilt list at once, so the recovery holds even if this session ends badly.
        if (listUnreadable) SavedWorkspaces.SaveWorkspaces();

        // ── 5. Feature system ────────────────────────────────────────────────
        // Builds the (cached) discovery index — on a normal launch this loads NO feature assemblies.
        // Each assembly is loaded + activated lazily (first page, handler query, or the post-paint warm-up
        // of StartBackground); activation registers that assembly's global configs, archive handlers /
        // codecs (into the VFS) and theme contributions (folded below the theme applied in step 1), and runs the
        // feature's own setup for the session (IFeatureStartup) — the file system's file map and registries among them.
        Features = new FeatureManager(Catalog, Config, platform.Ui, platform.Themes, LocationProviders, logs);

        // The app-wide tools every workspace's features are given by their contract: the help pages, the local tools above, and the
        // platform's printer.
        Features.ProvideTool<IHelpPages>(help);
        Features.ProvideTool<IPictureTools>(pictureTools);
        Features.ProvideTool<IPictureSelection>(pictureSelection);
        Features.ProvideTool<IPageReading>(pageReading);
        Features.ProvideTool<IPictureErasing>(pictureErasing);
        Features.ProvideTool<ISceneDepth>(sceneDepth);
        Features.ProvideTool(platform.Printing);
        Features.ProvideTool(platform.Diagrams);
        // What the OS answers that a feature may ask for by its contract: the serial ports, pictures and sound decoded by the OS's codecs,
        // the speakers, and films encoded by the OS's encoders.
        Features.ProvideTool(Native.SerialPorts);
        Features.ProvideTool(Native.Pictures);
        Features.ProvideTool(Native.Sound);
        Features.ProvideTool(Native.SoundDecoder);
        Features.ProvideTool(Native.Video);

        // UI-test automation (--uiTest) drives the app far faster than a human and would outrun the
        // post-paint background warm-up, racing features that haven't loaded yet. Force every feature
        // assembly to load + activate synchronously now so the whole app is ready before automation starts.
        if (options.UiTest) Catalog.EnsureAllActivated();
        _log.StartupMilestone("Init.Features");

        // ── 6. Runtimes — the factory each is built by, the live ones, and what each window is given ──
        RuntimeFactory = new WorkspaceRuntimeFactory(new RuntimeSessionServices(
            Config, Shell, Security, Providers, SavedWorkspaces, Features, Activities, Inbox.Post, VirtualFileSystem.Instance,
            LocationProviders, Discovered,
            new StoredCredentialSource(Native.Secrets), () => _firstDiscovery,
            platform.Ui, Folders, OperatingSystem.IsWindows() ? new ElevatedBridgeLauncher() : null, platform.Clipboard, platform.Pickers, Native.DesktopWindows,
            Dependencies, Language, Views,
            new WorkspaceAssistants(Features, Providers, Shell, Security, Generations, Language, platform.Framing, new SystemSpeechDevices(Native.Sound),
                                    Activities, Inbox.Post).Create,
            logs));
        // A workspace left stays dormant for as long as the person has said, then ends; a deleted one ends with its last window.
        // A runtime's providers are loaded and built once its first window has drawn (FirstWindowDrawn), its AI bar saying the AI is
        // starting meanwhile. UI automation types into the bar at once, so under it they are connected as each runtime starts.
        if (!options.UiTest) RuntimeFactory.DeferConnecting();
        Workspaces = new WorkspaceRuntimes(RuntimeFactory, platform.Ui, () => TimeSpan.FromMinutes(Shell.DormantWorkspaceMinutes),
                                           SavedWorkspaces.Workspaces.Contains, TimeProvider.System, logs.CreateLogger<WorkspaceRuntimes>());
        Windows = new WindowServices(Config, Shell, Activities, Workspaces, Inbox, Dependencies, Language, Features, Providers, SavedWorkspaces,
        updates, options.Logging, new WorkspaceWindows(SavedWorkspaces, Workspaces, platform.Ui), Native.LoginStartup);
        _log.StartupMilestone("Init.Workspaces");

        // ── 7. Damaged config: say so, say what came back ────────────────────
        // Settings that could not be read are already on defaults and on record in the crash log; this is
        // what tells the user, rather than leaving them to notice. The setup wizard opens for the same
        // reason (SetupWizardViewModel.Build re-asks on an unreadable config), so this is the account of
        // what happened and the wizard is the re-verification.
        ReportUnreadableConfigs(recoveredWorkspaces);

        // ── 8. About — read-only Options section (registered last so it sorts to the bottom) ──
        var aboutConfig = new AboutConfig();
        Config.Register(aboutConfig, aboutConfig.ConfigName);

        // ── 9. The machine's locations — looked for once, for every workspace, off the UI thread ──
        // The backends are loaded and the first look started now, beside the first window's build rather than ahead of it; a
        // runtime lets it finish, up to a point, before it mounts (WorkspaceRuntimeFactory.AwaitFirstDiscovery).
        _firstDiscovery = Task.Run(() =>
        {
            Features.Activation.EnsureLocationProviders();
            return Discovered.StartAsync();
        });
    }

    /// <summary>A download a choice waited on has landed: <paramref name="model"/> becomes <paramref name="workspace"/>'s
    /// <paramref name="slot"/> model, saved, and the workspace's runtime takes it up without closing its tabs.</summary>
    private void UseLocalModel(Workspace workspace, LocalSlot slot, ProviderModelPair model)
    {
        SavedWorkspaces.UseLocalModel(workspace, slot, model);
        Workspaces.Reacquire(workspace);
    }

    /// <summary>Opens the About page, which lists every component and what the last probe found of each, in a window open on the
    /// session; nothing while none is open.</summary>
    private void ShowComponents()
    {
        if (Workspaces.FirstWithWindows?.ShellServices is IShellServices shell) shell.OpenOptions("about");
    }

    /// <summary>The first window has drawn: the open workspaces connect their providers, and the models assigned to them load ahead
    /// from now, so none of it competes with the frame.</summary>
    public void FirstWindowDrawn()
    {
        RuntimeFactory.ConnectEveryRuntime();
        _residency.Open();
    }

    /// <summary>Connects every open workspace's providers now — for a start that shows no window (<c>--prestart</c>), which has no
    /// frame to wait for.</summary>
    public void ConnectProviders() => RuntimeFactory.ConnectEveryRuntime();

    /// <summary>The sweep of the app's own drafts, started with the background work; null until then.</summary>
    private DraftSweeping? _draftSweeping;

    /// <summary>The background work, once started; null until then.</summary>
    private Task? _background;

    /// <summary>
    /// Loads and activates the remaining feature assemblies off the UI thread — archive backends first, so browsing into an
    /// archive works as early as possible — so deferred features and their handlers, themes and configs are ready within a
    /// second or two of the first frame without competing with it. Started once: a later call returns the same task, which ends
    /// when every feature is active.
    /// </summary>
    public Task StartBackground()
    {
        if (_background is not null) return _background;

        // Drafts are the app's to clear, never Windows': a little after start-up, and daily while the app runs, every draft no tab
        // shows or would open again that has gone untouched too long, or is past the drafts' budget.
        _draftSweeping ??= new DraftSweeping(TabPathsWhenIdleAsync, paths => DraftLocation.Sweep(paths), TimeProvider.System);
        _draftSweeping.Start();
        return _background = Task.Run(() => Catalog.WarmUpAll(["Nexaflow.Features.Compressed", "Nexaflow.Features.Email"]));
    }

    /// <summary>The paths the open tabs and every workspace's saved tabsets name, asked on the UI thread once it has drawn and handled
    /// its input: the sweep itself runs off it.</summary>
    private Task<IReadOnlyList<string>> TabPathsWhenIdleAsync()
    {
        var named = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Ui.PostInBackground(() =>
        {
            try { named.SetResult(SavedWorkspaces.TabPaths(Workspaces.OpenTabs())); }
            catch (Exception ex) { named.SetException(ex); }
        });
        return named.Task;
    }

    /// <summary>
    /// Ends the session, in the reverse of the order it started: every workspace runtime still running — with windows, on
    /// standby or none — then the watches, the models held ahead, and the AI host. The runtimes let go of what they hold on
    /// the calling thread, the UI thread; what is waited on after that never needs it, so a synchronous wait on the UI
    /// thread cannot deadlock. Each wait is bounded. Ending again does nothing.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        if (_ended) return ValueTask.CompletedTask;
        _ended = true;

        _log.LogInformation("session ending");
        _draftSweeping?.Dispose();
        Windows.WorkspaceWindows.Dispose();
        Workspaces.Dispose();
        var runtimesEnding = RuntimeFactory.EndAllAsync();
        Folders.Dispose();
        return new ValueTask(FinishAsync(runtimesEnding));
    }

    private async Task FinishAsync(Task runtimesEnding)
    {
        await Bounded(runtimesEnding, RuntimesPatience, "the workspaces' connections").ConfigureAwait(false);
        await Bounded(_residency.DisposeAsync().AsTask(), ResidencyPatience, "model residency").ConfigureAwait(false);
        // Closing the pipe ends the host; it is killed if it lingers. The job object is the backstop for a crash.
        await Bounded(_aiHost.DisposeAsync().AsTask(), AiHostPatience, "the AI host").ConfigureAwait(false);
    }

    /// <summary>Waits for <paramref name="ending"/> no longer than <paramref name="patience"/>, recording what did not finish.</summary>
    private async Task Bounded(Task ending, TimeSpan patience, string what)
    {
        try { await ending.WaitAsync(patience).ConfigureAwait(false); }
        catch (TimeoutException) { _log.LogInformation("shutdown: {What} did not finish within {Seconds:0} s", what, patience.TotalSeconds); }
        catch (Exception ex) { _log.LogWarning(ex, "ending {What}", what); }
    }

    /// <summary>
    /// The app's AI host client. Its store is the machine's own (<c>%ProgramData%\Smile-Forge\Models</c>), into which the host moves the
    /// files Nexaflow kept in its own folder before the host kept them — or, where <c>NEXAFLOW_AI_DIR</c> names a folder, that folder:
    /// a test's. A UI test's host downloads nothing. The host keeps its log beside <paramref name="sessionLog"/>'s while that is on, and
    /// one that ends without being asked to is put on record in <paramref name="log"/>.
    /// </summary>
    private static AiHostClient StartAiHost(IAiHostSystem? system, string executable, int memoryShare, bool uiTest, SessionLogProvider sessionLog, ILogger log)
    {
        string? testStore = LocalAiFolder.Configured();
        var launcher = new ProcessAiHostLauncher(executable,
                                                 store: testStore,
                                                 adoptFrom: testStore is null ? [LocalAiFolder.Root()] : [],
                                                 memoryShare: memoryShare,
                                                 logDirectory: () => sessionLog.Folder,
                                                 downloads: !uiTest);
        // A run on a store of its own, or under a UI test, keeps to a host of its own: the service's store is the machine's. A journey of
        // the service itself joins it as the app does.
        bool joins = testStore is null && !uiTest || Environment.GetEnvironmentVariable("NEXAFLOW_TEST_JOIN_SERVICE") == "1";
        var host = new AiHostClient(system, launcher, app: "Nexaflow", service: joins && system is not null ? AiHostService.OnThisMachine(system) : null);
        // A host's end is recorded only while the user keeps logs; the request it took down fails on its own.
        host.HostExited += (_, e) => RecordAiHostEnded(log, e);
        return host;
    }

    /// <summary>
    /// An AI host that ended without being asked to, put on record: why — its exit with the code named, or the watchdog or the pipe
    /// that ended it — and the last lines it wrote to its error output, where a native fault's own words go. The host's own log is
    /// the <c>aihost-…-{pid}.log</c> beside the session's, and its whole error output the <c>aihost-stderr-…</c> file. Kept by the
    /// session's log alone, so nothing is written while safety logging is off.
    /// </summary>
    internal static void RecordAiHostEnded(ILogger log, AiHostExitedEventArgs exit)
    {
        log.LogInformation("AI host process {ProcessId} lost: {Reason}", exit.ProcessId, exit.Reason);
        foreach (var line in exit.LastErrors)
            log.LogInformation("AI host process {ProcessId} error output: {Line}", exit.ProcessId, line);
    }

    /// <summary>
    /// Once the model store has first been read — by whatever first needed the models on this machine, which starts the AI host — the
    /// folder an older build kept speech models in is retired, and a machine that had the CUDA pack has this version's put in its place.
    /// </summary>
    private async Task FollowModelStoreAsync(AiHostModelStore store)
    {
        await store.Read.ConfigureAwait(false);
        _ = Task.Run(LocalAiFolder.RetireWhisperCpp);
        if (!_options.UiTest) await _cudaPack.Value.ReplaceEarlierAsync();
    }

    /// <summary>
    /// Posts one message naming the settings that could not be read this launch and the workspaces
    /// recovered from their data folders. Persistent (not a passing toast): it is the record of settings
    /// the user is expected to check, and the wizard that opens beside it covers the re-verification.
    /// </summary>
    private void ReportUnreadableConfigs(IReadOnlyList<string> recoveredWorkspaces)
    {
        var unreadable = Config.GetUnreadableConfigs();
        if (unreadable.Count == 0) return;

        var body = Str.Format("Shell.Notifications.UnreadableFormat", string.Join(", ", unreadable), _options.Logging.Crash.CurrentPath);

        if (recoveredWorkspaces.Count > 0)
            body += " " + Str.Format("Shell.Notifications.RecoveredFormat", recoveredWorkspaces.Count, string.Join(", ", recoveredWorkspaces));

        Inbox.Post(new NotificationItem
        {
            Title     = Str.Get("Shell.Notifications.UnreadableTitle"),
            Body      = body,
            Severity  = MessageSeverity.Warning,
            ShowToast = true,
        });
    }

    /// <summary>
    /// Recursively deletes <paramref name="dir"/>, retrying briefly to wait out any handle the exiting
    /// previous instance still holds. Best-effort: gives up quietly after the retry budget.
    /// </summary>
    private static void DeleteDirectoryWithRetry(string dir)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch { Thread.Sleep(100); }
        }
    }
}
