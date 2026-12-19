using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Microsoft.Extensions.Logging;
using Nexaflow.Features.Common.Help;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Media.Audio;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Shell;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using NSubstitute;
using Nexaflow.Shell.Platform;
using Nexaflow.IO.Native;
using Nexaflow.IO.Common.Shell;
using Nexaflow.AiHost.Client;
using Nexaflow.IO.Common.Video;

namespace Nexaflow.Tests.Runtimes;

/// <summary>
/// The suite's workspace runtimes, built as the app builds them — through a <see cref="WorkspaceRuntimeFactory"/> — but
/// unstarted: wired with their assistant, shell services, file system and feature scope, with no provider acquired, nothing
/// mounted and nothing run in the background. Their conversations go under the suite's own config root
/// (<see cref="TestSession"/>). Their session ships the language packs but no help, so their assistants offer no help tools.
/// </summary>
internal static class TestRuntimes
{
    /// <summary>
    /// The suite's configuration, made as the session makes it — kept in this process's folders, which are the suite's own config
    /// root (<see cref="TestSession"/>), its faults on record in the suite's crash log there (<see cref="Logging"/>) — the
    /// first time a test asks, and shared by the feature system, the provider pool and every saved list the suite builds, as the
    /// session's is.
    /// </summary>
    public static ConfigManager Config => _config.Value;

    private static readonly Lazy<ConfigManager> _config = new(() =>
    {
        var folders = AppDataFolders.ForThisProcess();
        return new ConfigManager(folders.BaseDir, folders.LocalDir, Native.Protector, Native.Secrets, LoggerFor<ConfigManager>());
    });

    /// <summary>What this OS answers, made as the session makes it.</summary>
    public static NativeSystem Native => _native.Value;

    private static readonly Lazy<NativeSystem> _native = new(NativeSystem.ForThisMachine);

    /// <summary>
    /// The suite's logs, made as the app makes them over this process's folders — the suite's own config root
    /// (<see cref="TestSession"/>) — so a fault a test meets is on record in the crash log there. Nothing turns the session's
    /// log on.
    /// </summary>
    public static ShellLogging Logging => _logging.Value;

    private static readonly Lazy<ShellLogging> _logging =
        new(() => ShellLogging.Open(AppDataFolders.ForThisProcess(), App.Version, uiTest: false, profileStartup: false));

    /// <summary>A logger in the suite's logs (<see cref="Logging"/>), for what a test builds that takes one.</summary>
    public static ILogger<T> LoggerFor<T>() => Logging.Factory.CreateLogger<T>();

    /// <summary>The suite's UI thread (<see cref="UiTurns"/>), as the session's: what a test that builds session services hands them.</summary>
    public static IUiThread CurrentUi() => UiTurns.Ui;

    /// <summary>A catalogue of the features beside the tests, indexing Avalonia's views as the app's does.</summary>
    public static FeatureCatalog NewCatalog() => new(Config.BaseDir, App.Version, typeof(ViewForAttribute),
        [typeof(App).Assembly, typeof(FeatureCatalog).Assembly, typeof(AIService).Assembly], LoggerFor<FeatureCatalog>());

    /// <summary>
    /// The suite's appearance — the shell's themes over the suite's application, on a power source that never runs on battery — made as
    /// the suite starts (<see cref="TestSession"/>), on the UI thread, which owns the resources it merges into. Not when a test
    /// first asks: a test on a pool thread making it then would hold the feature system's making while it waited on the UI thread, where
    /// a test running there can be waiting on the feature system in turn.
    /// </summary>
    public static ShellAppearance Appearance => _appearance ?? throw new InvalidOperationException("The suite's appearance is made as the suite starts.");

    private static ShellAppearance? _appearance;

    /// <summary>Makes the suite's appearance (<see cref="Appearance"/>) on its UI thread: once, as the suite starts.</summary>
    public static void MakeAppearance()
        => _appearance = UiTurns.Ui.Run(() => new ShellAppearance(new ThemeManager(Application.Current!), new BatteryAnimationGuard(Substitute.For<IPowerSource>())));

    /// <summary>Pages for no config: every section a test builds shows its settings as rows.</summary>
    public static ConfigPageModels RowsOnly => _rowsOnly.Value;

    private static readonly Lazy<ConfigPageModels> _rowsOnly = new(() => new(_ => null, session: null, Appearance));

    /// <summary>A configuration of its own under <paramref name="baseDir"/>, what stays on this machine alone kept beside it as
    /// <c>local</c> — for a test that reads what it registers or saves — its faults on record in <paramref name="faultLog"/>, or
    /// in the suite's logs.</summary>
    public static ConfigManager ConfigIn(string baseDir, ILogger<ConfigManager>? faultLog = null)
        => new(baseDir, Path.Combine(baseDir, "local"), Native.Protector, Native.Secrets, faultLog ?? LoggerFor<ConfigManager>());

    /// <summary>A factory whose runtimes run their assistant's slow work on <paramref name="tasks"/>, telling
    /// <paramref name="notify"/> as each piece ends — their UI thread the calling thread — and write their workspace back to
    /// <paramref name="savedWorkspaces"/> (a list of one default workspace when none is given). Nobody holds a secret for their
    /// connections, and none are made. Their shell and security settings are the defaults. They have no window, so nothing is picked
    /// in a file dialog.</summary>
    public static WorkspaceRuntimeFactory FactoryWith(BackgroundActivityManager? tasks, Action<NotificationItem> notify,
                                                      WorkspaceManager? savedWorkspaces = null, ISpeechDevices? speech = null,
                                                      IDesktopWindowList? desktop = null, bool canElevate = true, IFilePickers? pickers = null)
    {
        var ui        = UiTurns.Ui;
        var locations = new LocationProviderRegistry();
        var dependencies = new ExternalDependencyRegistry(ui, Features.Catalog, [new AiHostReading(holds: null, executable: AiHostInstall.ExecutablePath(system: null)), Native.ComputeHardware]);
        var shell     = new ShellConfig();
        var security  = new SecurityConfig();
        var language  = new LanguageManager(Path.Combine(AppContext.BaseDirectory, "Languages"), AssemblyLanguagePack.Load, LoggerFor<LanguageManager>());
        return new WorkspaceRuntimeFactory(new RuntimeSessionServices(
            Config, shell, security,
            Providers, savedWorkspaces ?? SavedListOf(), Features, tasks, notify, VirtualFileSystem.Instance, locations,
            new DiscoveredLocations(locations), Substitute.For<ICredentialSource>(), FirstDiscovery: () => Task.CompletedTask,
            ui, new FolderActivity(ui, Native.FolderChanges), canElevate ? new ElevatedBridgeLauncher() : null, Substitute.For<IShellClipboard>(), pickers ?? Substitute.For<IFilePickers>(),
            desktop ?? Native.DesktopWindows,
            dependencies, language,
            PageViews.FromCatalog(Features.Catalog, dependencies, showComponents: () => { }, Logging), NewAssistant: new WorkspaceAssistants(Features, Providers, shell, security, new GenerationHistoryConfig(), language, new AvaloniaPictureFitting(), speech ?? Substitute.For<ISpeechDevices>(), tasks, notify).Create, Logs: Logging.Factory));
    }

    /// <summary>
    /// The suite's provider pool, made as the session makes it but over no AI host: no model files, nothing loaded ahead and no
    /// app-wide service — shared by every runtime and saved list the suite builds, as the session's is.
    /// </summary>
    public static ProviderManager Providers => _providers.Value;

    private static readonly Lazy<ProviderManager> _providers = new(() => new(Config, activityManager: null, assets: null, residency: null, services: [], LoggerFor<ProviderManager>()));

    /// <summary>A saved list holding <paramref name="workspaces"/> — one default workspace when none is given — read through the
    /// suite's provider pool and written, when saved, under the suite's config root (<see cref="TestSession"/>), where
    /// each workspace's folders are.</summary>
    public static WorkspaceManager SavedListOf(params Workspace[] workspaces) => SavedListIn(Config, workspaces);

    /// <summary>A saved list holding <paramref name="workspaces"/>, as <see cref="SavedListOf"/>, kept in <paramref name="config"/> —
    /// for a test that reads back what the list writes.</summary>
    public static WorkspaceManager SavedListIn(ConfigManager config, params Workspace[] workspaces)
        => new(new WorkspacesConfig { Contexts = [.. workspaces] }, Providers, config, LoggerFor<WorkspaceManager>());

    /// <summary><paramref name="workspace"/>, saved in a list of its own — as every workspace a session runs is in its saved list,
    /// which is what gives it its folders, here under the suite's config root.</summary>
    public static Workspace Saved(Workspace workspace)
    {
        SavedListOf(workspace);
        return workspace;
    }

    /// <summary>
    /// The suite's feature system, made as the session makes it — over a catalogue of the suite's output, its features activated
    /// into the suite's config root (<see cref="TestSession"/>), and given the help pages the Help page's registration is
    /// built with — the first time a test asks, and shared by every runtime the suite builds, as the session's is.
    /// </summary>
    public static FeatureManager Features => _features.Value;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkspaceRuntime, IMp4Encoder> OwnFilms = [];

    /// <summary>Has the features of <paramref name="runtime"/> encode films with <paramref name="films"/>, in place of the OS's encoders.</summary>
    public static void FilmWith(WorkspaceRuntime runtime, IMp4Encoder films) => OwnFilms.AddOrUpdate(runtime, films);

    private static readonly Lazy<FeatureManager> _features = new(() =>
    {
        var features = new FeatureManager(NewCatalog(), Config,
                                          UiTurns.Ui, Appearance, new LocationProviderRegistry(), Logging.Factory);
        // As the app does: the session's help pages. The suite has no window, so nothing it builds prints.
        var language = new LanguageManager(Path.Combine(AppContext.BaseDirectory, "Languages"), AssemblyLanguagePack.Load,
                                           LoggerFor<LanguageManager>());
        var help     = new HelpLibrary(language, ContentLanguages.Draws);
        features.ProvideTool<IHelpPages>(help);
        features.ProvideTool<IPrinting>(Substitute.For<IPrinting>());
        // What the OS answers that a feature may ask for, as the host provides it.
        features.ProvideTool(Native.SerialPorts);
        features.ProvideTool(Native.Pictures);
        features.ProvideTool(Native.Sound);
        features.ProvideTool(Native.SoundDecoder);
        // Films encoded by the OS's encoders — or, for a runtime a test gives its own (FilmWith), by that.
        features.Injector.Injectables.Add<IMp4Encoder>(nameof(IMp4Encoder), runtime => OwnFilms.TryGetValue(runtime, out var own) ? own : Native.Video);
        return features;
    });

    /// <summary>A wired, unstarted runtime for <paramref name="workspace"/> (a fresh default one when none is given), saved in a list
    /// of its own — kept in <paramref name="config"/>, or the suite's configuration — standing ready for a launch that has not come
    /// yet when <paramref name="standby"/>.</summary>
    public static WorkspaceRuntime Unstarted(Workspace? workspace = null, bool standby = false, ConfigManager? config = null,
                                             IDesktopWindowList? desktop = null, BackgroundActivityManager? tasks = null, IFilePickers? pickers = null)
    {
        var subject = workspace ?? new Workspace();
        var runtime = FactoryWith(tasks, notify: _ => { }, SavedListIn(config ?? Config, subject), desktop: desktop, pickers: pickers).CreateUnstarted(subject);
        runtime.IsStandby = standby;
        return runtime;
    }
}
