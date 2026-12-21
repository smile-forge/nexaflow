using System.Diagnostics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.Input;

using Microsoft.Extensions.Logging;
using Microsoft.Win32;

using Nexaflow.Media.Audio;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.Shell.Platform;
using Nexaflow.Shell.Services;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Shell.Windows;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.IO.Common.Cloud;
using Nexaflow.IO.Common.Shell;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Shell.Lifetime;

/// <summary>
/// The session this process runs, from its start to its end: the command line read, the logs and fault handlers in place, the
/// single-instance guard, the session (<see cref="ShellHost"/>) opened on Avalonia, the setup wizard the first time a window is due,
/// the windows each launch asks for, the window a resident app keeps ready, the update check — and, at the end, everything closed in
/// order, the logs last.
/// </summary>
internal sealed class ShellLaunch(ShellLifetime lifetime)
{
    /// <summary>The single-instance guard: the mutex this process holds and the pipe later launches hand their requests over.</summary>
    private readonly SingleInstanceService _singleInstance = new();

    /// <summary>Where this build stands against its newest release — one per process, shared by the startup check's toast and Options
    /// → About, so an offer outlives the toast that announced it.</summary>
    private AppUpdates _updates = null!;

    /// <summary>The process's logs: made first, before anything that logs, and ended last.</summary>
    private ShellLogging _logging = null!;

    /// <summary>What the launch itself logs: the steps of its start and end, and the faults its handlers catch.</summary>
    private ILogger<ShellLaunch> _log = null!;

    /// <summary>Whether a fault that reached the UI thread's last-resort handler is still worth handling.</summary>
    private DispatcherFaultPolicy _faultPolicy = null!;

    /// <summary>Avalonia's binding errors, handed to the logs under <c>--uiTest</c>; null otherwise.</summary>
    private IDisposable? _bindingErrors;

    /// <summary>The session: open from the start on, ended in <see cref="End"/>.</summary>
    private ShellHost? _host;

    /// <summary>The clipboard the session reads and writes, listening for its changes until the app ends.</summary>
    private AvaloniaShellClipboard? _clipboard;

    /// <summary>The views the session's pages are drawn with, made for it as it opens and handed to every window.</summary>
    private PageViews? _pageViews;

    /// <summary>How windows look — the theme, the battery guard, the text size — applied as the session opens and live from Options.</summary>
    private ShellAppearance _appearance = null!;

    /// <summary>The window a resident app keeps ready while none is open; null in an app that is not resident.</summary>
    private StandbyWindow? _standby;

    /// <summary>Whether the first window of this process has already run the setup check.</summary>
    private bool _setupShown;

    /// <summary>A UI journey is driving the app (<c>--uiTest</c>): no setup wizard, eager feature activation, no voice-model download.</summary>
    private bool _uiTest;

    /// <summary>The relaunch "Reset Config" issued (<c>--reset</c>): the session wipes the app's data before it opens.</summary>
    private bool _resetRequested;

    /// <summary>A harness is profiling the start (<c>--timing</c> or <c>NEXAFLOW_STARTUP_TIMING=1</c>): the single-instance guard and
    /// the wizard are bypassed so it can cold-start repeatedly, and the process ends once its first window has drawn.</summary>
    private bool _profilingStartup;

    /// <summary>The page a <c>--openTab</c> launch opens in its window, with its <c>--tabParam</c>s; null for the workspace's own tabs.</summary>
    private LaunchTab? _openTab;

    private PlatformServices Platform => lifetime.Platform;

    /// <summary>Starts the session, in order. A throw from opening the session or its first window ends the launch.</summary>
    public void Start()
    {
        var args     = lifetime.Args;
        var prestart = Has(args, "--prestart");
        _uiTest         = Has(args, "--uiTest");
        _resetRequested = Has(args, "--reset");
        _profilingStartup = Has(args, "--timing") || Environment.GetEnvironmentVariable("NEXAFLOW_STARTUP_TIMING") == "1";

        // Where this launch keeps its configuration, and what stays on this machine alone.
        var folders = AppDataFolders.ForThisProcess();

        // The logs, before anything that writes to them.
        _logging     = ShellLogging.Open(folders, App.Version, _uiTest, _profilingStartup);
        _log         = _logging.Factory.CreateLogger<ShellLaunch>();
        _faultPolicy = new DispatcherFaultPolicy(() => DateTimeOffset.Now);

        // A stray UI-thread fault must not take the whole shell down; a throw on another thread and a faulted task nobody awaited are
        // recorded rather than swallowed whole.
        Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException      += OnUnobservedTaskException;
        if (OperatingSystem.IsWindows()) SystemEvents.SessionEnding += OnSessionEnding;

        if (_uiTest) _bindingErrors = BindingErrorSink.Attach(_logging.Factory);

        // The release source is made by the first check or install, so the updater's libraries load then, not before the window.
        _updates = new AppUpdates(
            () => new UpdatumReleaseSource(HandOverToInstaller, StrandedMidUpdate),
            action =>
            {
                if (Dispatcher.UIThread.CheckAccess()) action();
                else Dispatcher.UIThread.Post(action);
            },
            (attempt, ex) => _log.LogWarning(ex, "{Attempt}", attempt));

        _openTab = OpenTab(args);

        _log.LogInformation("startup{Mode}", prestart ? " as the login daemon (--prestart)"
                                           : _uiTest  ? " under UI automation (--uiTest)"
                                           : "");
        _log.StartupMilestone("Start");

#if !DEBUG
        // A timing run that is not resident skips the guard so the cold-start harness can loop; a resident one still takes it, so a
        // later launch routes its window request here.
        if (!(_profilingStartup && !prestart) && !_singleInstance.TryAcquire())
        {
            // A daemon or a window already owns the instance. A plain launch hands over what it asked for; a --prestart launch never
            // opens a window, so it just ends.
            if (!prestart) SingleInstanceService.ForwardLaunch(LaunchRequest.Parse(args), Platform.Foreground);
            lifetime.Shutdown();
            return;
        }
#endif

        lifetime.IsResident = prestart;

        // A later launch hands this one what it asked for. Listening starts first, so a launch never waits behind the start below.
        var ui = new AvaloniaUiThread(Dispatcher.UIThread);
        _singleInstance.StartListening(ui, launch => { if (_host is not null) OpenForwardedLaunch(launch); });

        // The session and the first window — a throw from here ends the launch rather than leaving it running with no window while
        // it holds the single-instance guard.
        try
        {
            OpenSession(ui, folders);
            _log.StartupMilestone("InitializeApp");

            // A --prestart daemon shows nothing now; the wizard runs the first time a window is due.
            if (!prestart) ActOnLaunch(LaunchRequest.Parse(args), activate: false);
            _log.LogInformation("startup complete; {Window}", prestart ? "windowless until a window is asked for" : "first window created");
        }
        catch (Exception ex)
        {
            new StartupFailure(_log, () => _logging.Crash.CurrentPath, _singleInstance.Dispose, Alert, lifetime.Shutdown)
                .Handle(ex, attended: !prestart && !_uiTest && !_profilingStartup);
            return;
        }

        // A resident start shows no window, so nothing waits behind the jump list, nor behind the providers it connects.
        if (prestart)
        {
            PublishJumpList();
            _host!.ConnectProviders();
        }

        // A resident app keeps a window ready while it has none open: the first once the warm-up below has finished, so it is built
        // with every feature's theme and configs in place, then one each time the last window closes.
        if (prestart)
        {
            var standby = new StandbyWindow(_host!.Workspaces, StandbyTarget, ws => BuildFirstWindow(ws, opening: new WindowOpening(null, null)));
            _host.Workspaces.LastWindowClosed += (_, _) => standby.Schedule(StandbyWindow.AfterLastWindow);
            _standby = standby;
        }

        // The session's background work: the remaining features load and activate off the UI thread. A resident start shows no
        // window, so it starts now; a launch with a window starts it once that window's first frame has drawn (FollowFirstFrame),
        // so none of it competes with the frame.
        if (_standby is { } ready)
            _host!.StartBackground().ContinueWith(_ => Dispatcher.UIThread.Post(() => ready.Schedule(TimeSpan.Zero)), TaskScheduler.Default);

        // The update check, resident or not (a daemon posts what it finds; the first window toasts it). Not on a first run.
        if (!_host!.Config.IsFirstRun)
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(10));
                await CheckForUpdates();
            });
    }

    /// <summary>Ends the session, in order — the logs last.</summary>
    public void End(int exitCode)
    {
        if (_log is null) return;   // nothing was started
        _log.LogInformation("shutdown begun (exit code {ExitCode})", exitCode);

        // The session ends: every workspace still running, the watches, the models held ahead, the AI host — each wait bounded.
        _host?.DisposeAsync().AsTask().Wait();
        _clipboard?.Dispose();
        _singleInstance.Dispose();

        // The logs end last: a burst the crash log is still counting is written out, and the session's log closed on its last line.
        _bindingErrors?.Dispose();
        if (OperatingSystem.IsWindows()) SystemEvents.SessionEnding -= OnSessionEnding;
        _log.LogInformation("shutdown complete");
        _logging.Dispose();
    }

    private static bool Has(IReadOnlyList<string> args, string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    /// <summary>The page a <c>--openTab &lt;PageKind&gt;</c> launch opens, with each <c>--tabParam key=value</c>; null without one.</summary>
    internal static LaunchTab? OpenTab(IReadOnlyList<string> args)
    {
        var at = args.ToList().FindIndex(a => string.Equals(a, "--openTab", StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 1 >= args.Count) return null;

        var given = new Dictionary<string, string>();
        for (var i = 0; i + 1 < args.Count; i++)
            if (string.Equals(args[i], "--tabParam", StringComparison.OrdinalIgnoreCase) && args[i + 1].IndexOf('=') is > 0 and var equals)
                given[args[i + 1][..equals]] = args[i + 1][(equals + 1)..];
        return new LaunchTab(args[at + 1], given);
    }

    /// <summary>
    /// Opens the session on Avalonia — the clipboard, the pickers, the theme and the views are Avalonia's — and wires what the session
    /// cannot name: the window a workspace rebuild opens, ending with the last window, and the taskbar's jump list.
    /// </summary>
    private void OpenSession(AvaloniaUiThread ui, AppDataFolders folders)
    {
        _appearance = new ShellAppearance(new ThemeManager(Application.Current!), new BatteryAnimationGuard(Platform.Power));
        _clipboard  = new AvaloniaShellClipboard(() => lifetime.Foremost, Platform.ClipboardWatch());

        var host = new ShellHost(
            new ShellHostOptions(folders, App.Version, _resetRequested, _uiTest, _logging),
            new ShellPlatform(ui, _clipboard, new AvaloniaFilePickers(lifetime), _appearance, typeof(ViewForAttribute), typeof(App).Assembly,
                              ContentLanguages.Draws, new AvaloniaPictureFitting(), new ForemostWindowPrinting(lifetime),
                              new AvaloniaDiagramPictures(), _appearance.Apply,
                              (catalog, dependencies, showComponents, logging) => _pageViews = PageViews.FromCatalog(catalog, dependencies, showComponents, logging)),
            _updates);
        _host = host;

        // Faces programs keep beside the installed ones — Office's cloud fonts — found by the names documents give them, as Word finds them.
        SystemFaces.Include(host.Native.ProgramFonts.Files().Select(file => (Func<Stream>)(() => File.OpenRead(file))));
        // Every window asks its file icons, the pictures in files' resources and cloud files' sync states of IO's caches, which the
        // host has just bound to what this OS answers.
        Application.Current!.Styles.Add(ShellPictures.OnEveryWindow(ShellFileIcons.Shared, ShellResourceIcons.Shared, ShellCloudStatuses.Shared));

        // The window a runtime opens into for a tear-off, a "new window" or a workspace rebuild, with nothing of its own to open.
        host.Workspaces.WindowFactory = ws => new NexaWindow(host.Windows, _pageViews!, _appearance, Platform, ws, opening: null).ViewModel;

        // The session says when its last window has closed; the lifetime decides whether that ends the app.
        host.Workspaces.LastWindowClosed += (_, _) => lifetime.OnSessionIdle();

        // The taskbar's jump list: one entry per workspace, kept with the saved list. First published by PublishJumpList, once nothing
        // is waiting on the UI thread.
        host.SavedWorkspaces.WorkspacesRefreshed += (_, _) => ui.Post(() => Platform.JumpList.Publish(host.SavedWorkspaces.Workspaces));
    }

    // ── Launches ──────────────────────────────────────────────────────────

    /// <summary>Acts on a later launch the single-instance guard handed over, as this process acts on its own, bringing the window it
    /// opens or opens into forward.</summary>
    private void OpenForwardedLaunch(LaunchRequest launch)
    {
        _log.StartupWindowRequested();
        ActOnLaunch(launch, activate: true);
    }

    /// <summary>
    /// Acts on <paramref name="launch"/>. Without an item it opens a new window in the workspace it names (a jump-list entry), or the
    /// first one. An item goes to the workspace it names, or else to the one <see cref="WorkspaceManager.WorkspaceForOpenedPath"/>
    /// picks, and opens in that workspace's window — a new window only when it has none.
    /// </summary>
    private void ActOnLaunch(LaunchRequest launch, bool activate)
    {
        var host  = _host!;
        var named = Resolve(launch.WorkspaceName);
        if (launch.OpenPath is not { } path)
        {
            EnsureConfiguredThenCreateWindow(named ?? host.SavedWorkspaces.Workspaces[0], activate);
            return;
        }

        var workspace = named ?? host.SavedWorkspaces.WorkspaceForOpenedPath(host.Workspaces.WithWindows);
        if (host.Workspaces.Find(workspace)?.ShellServices is { HasWindows: true } shell) shell.OpenFromOutside(path);
        else EnsureConfiguredThenCreateWindow(workspace, activate, path);
    }

    /// <summary>
    /// A shell window for <paramref name="workspace"/>, after the first-run or after-update wizard the very first time a window is due
    /// (so a <c>--prestart</c> daemon shows nothing until its first real window). Finishing or skipping the wizard always goes on to
    /// the window. It opens <paramref name="openPath"/> when one is given, and otherwise the launch's page or the workspace's tabs.
    /// </summary>
    private NexaWindow EnsureConfiguredThenCreateWindow(Workspace workspace, bool activate, string? openPath = null)
    {
        // A standby window stands for a plain launch of its workspace: showing it is all this launch has left to do.
        if (openPath is null && _standby is { } standby && standby.Claim(workspace) is { } ready)
        {
            _log.StartupMilestone("StandbyShown");
            FollowFirstFrame(ready);
            return ready;
        }
        // Any other window opening ends the standby, which stands only while none is open.
        _standby?.Discard();

        // The wizard opens on the active monitor; the window after it opens on the same one.
        Screen? wizardScreen = null;

        if (!_setupShown)
        {
            _setupShown = true;

            // --uiTest and --timing bypass the wizard; the run is stamped all the same, so an update is still told apart.
            if (!_uiTest && !_profilingStartup && WizardFor(workspace) is { } wizard)
            {
                var window = new SetupWizardWindow(wizard);
                window.Closing += (_, _) => wizardScreen = window.Screens.ScreenFromWindow(window);
                RunUntilClosed(window);
            }

            FinishSetup();
        }

        var runtime = _host!.Workspaces.Open(workspace);
        _log.StartupMilestone("WorkspaceBootstrapped");

        var built = BuildFirstWindow(runtime, new WindowOpening(openPath, openPath is null ? _openTab : null));
        _log.StartupMilestone("NexaWindowBuilt");

        // Back where this workspace's last window was meant to be; the first time, on the wizard's monitor.
        if (workspace.LastWindowPlacement is { IsUsable: true } placement) ((IWindowHost)built.ViewModel).OpenAt(placement);
        else CenterOn(built, wizardScreen);
        built.Show();
        _log.StartupMilestone("WindowShown");
        FollowFirstFrame(built);
        if (activate) built.Activate();
        return built;
    }

    /// <summary>A runtime's first window, unshown, opening what <paramref name="opening"/> asks.</summary>
    private NexaWindow BuildFirstWindow(WorkspaceRuntime runtime, WindowOpening opening)
        => new(_host!.Windows, _pageViews!, _appearance, Platform, runtime, opening);

    /// <summary>
    /// What follows a launch's window drawing: models load ahead only then, so none of their loading competes with it, and a
    /// <c>--timing</c> run reports and ends. A window that drew before it was shown — a standby — is followed once the frame that shows
    /// it has drawn.
    /// </summary>
    private void FollowFirstFrame(NexaWindow window)
    {
        void Drawn()
        {
            // A --timing run reports the frame before anything that follows it runs, and ends.
            if (_logging.Timings is { } timings)
            {
                timings.Report();
                lifetime.Shutdown();
                return;
            }
            _host?.FirstWindowDrawn();
            // The background work the frame would have competed with; started once, by whichever window drew first.
            _host?.StartBackground();
            PublishJumpList();
        }

        // The window's next frame: a new window's first, a standby's the one that shows it. Not Opened, which Show raises before this is
        // reached. Posted below render priority, so the frame has drawn when Drawn runs.
        window.RequestAnimationFrame(_ => Dispatcher.UIThread.Post(Drawn, DispatcherPriority.Background));
    }

    private bool _jumpListPublished;

    /// <summary>
    /// Publishes the taskbar's jump list, once a launch: after its first window has drawn, or at once for a resident start that shows
    /// none. Building it costs tens of milliseconds of COM on the UI thread, which no first window should wait for.
    /// </summary>
    private void PublishJumpList()
    {
        if (_jumpListPublished || _host is not { } host) return;
        _jumpListPublished = true;
        Platform.JumpList.Publish(host.SavedWorkspaces.Workspaces);
    }

    /// <summary>Opens <paramref name="window"/> centred on <paramref name="screen"/>'s working area; with no screen, where the
    /// operating system puts it.</summary>
    private static void CenterOn(Window window, Screen? screen)
    {
        if (screen is null) return;
        var area    = screen.WorkingArea;
        var scaling = screen.Scaling;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(
            area.X + (int)Math.Max(0, (area.Width  - window.Width  * scaling) / 2),
            area.Y + (int)Math.Max(0, (area.Height - window.Height * scaling) / 2));
    }

    /// <summary>Shows <paramref name="window"/> and runs the UI thread until it closes: a dialog for a start-up that has no window to
    /// own one.</summary>
    private static void RunUntilClosed(Window window)
    {
        using var closed = new CancellationTokenSource();
        window.Closed += (_, _) => closed.Cancel();
        window.Show();
        Dispatcher.UIThread.MainLoop(closed.Token);
    }

    /// <summary>Tells the user a start-up failed, in a window of its own, before the app ends.</summary>
    private static void Alert(string message)
    {
        var ok = new Button { Content = Str.Get("Shell.Prompt.Ok"), HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90 };
        var window = new Window
        {
            Title                 = "Nexaflow",
            SizeToContent         = SizeToContent.WidthAndHeight,
            MaxWidth              = 560,
            CanResize             = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin   = new Thickness(20),
                Spacing  = 16,
                Children = { new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, ok },
            },
        };
        ShellTextOptions.ApplyTo(window);
        ok.Click += (_, _) => window.Close();
        RunUntilClosed(window);
    }

    // ── Setup and standby ─────────────────────────────────────────────────

    private SetupWizardViewModel? WizardFor(Workspace workspace)
        => SetupWizardViewModel.Build(workspace, ConfigPages(), _host!.Config, _host.Runs, _host.Features, _host.Providers, _host.SavedWorkspaces);

    /// <summary>
    /// The workspace a standby window is built for now — the first, which a plain launch opens — or null while none should stand: a
    /// window is open, the app is updating, the launch asked for a page of its own, the user has turned it off
    /// (<see cref="ShellConfig.KeepWindowReady"/>), or the setup wizard is still due.
    /// </summary>
    private Workspace? StandbyTarget()
    {
        if (lifetime.IsUpdating || _openTab is not null || _host?.Workspaces.AnyWindowsOpen == true) return null;
        if (_host?.Shell is not { KeepWindowReady: true }) return null;
        if (_host.SavedWorkspaces.Workspaces is not [var first, ..]) return null;
        return SettleSetupAhead(first) ? first : null;
    }

    /// <summary>Settles the setup ahead of the first window when it has nothing to ask, as that window would, and says whether it is
    /// settled — false while a wizard is due, which runs when a window is first asked for.</summary>
    private bool SettleSetupAhead(Workspace workspace)
    {
        if (_setupShown) return true;
        if (!_uiTest && !_profilingStartup && WizardFor(workspace) is not null) return false;
        _setupShown = true;
        FinishSetup();
        return true;
    }

    /// <summary>Ends the setup check before a first window: the run is stamped, so the next launch can tell an update, and the
    /// language the wizard's Shell step may have picked is selected before the window's strings resolve.</summary>
    private void FinishSetup()
    {
        _host!.Runs.Stamp();
        _host.Language.Select(_host.Shell.Language);
    }

    /// <summary>What a settings page in the wizard is drawn with: the session's views, over the services it hands every window.</summary>
    private ConfigPageModels ConfigPages() => ConfigPageModels.Drawn(_pageViews!.Registry, _host!.Windows, _appearance);

    private Workspace? Resolve(string? name)
        => string.IsNullOrEmpty(name)
            ? null
            : _host!.SavedWorkspaces.Workspaces.FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));

    // ── Reset and update ──────────────────────────────────────────────────

    /// <summary>
    /// Reset Config (Options → About): every setting deleted and the app started again on its first run. Nothing is written as the
    /// app goes down, the single-instance guard is released so the new process can take it, every window closes, and a fresh
    /// <c>--reset</c> process wipes the app's data before it opens. Reached only once the user has confirmed it.
    /// </summary>
    internal void ResetAndRestart()
    {
        _host?.Config.SuppressWrites();
        var exe = Environment.ProcessPath;

        _singleInstance.Dispose();
        lifetime.CloseAll();

        if (!string.IsNullOrEmpty(exe)) Process.Start(new ProcessStartInfo(exe, "--reset") { UseShellExecute = false });
        lifetime.Shutdown();
    }

    /// <summary>The startup check: when a newer release is offered, a persistent message with an Update action. The focused window
    /// toasts it; with none open yet, it waits in the inbox and toasts when one opens.</summary>
    private async Task CheckForUpdates()
    {
        if (await _updates.CheckAsync() is not { } offer) return;

        _host?.Inbox.Post(new NotificationItem
        {
            Title     = Str.Format("Shell.Notifications.UpdateFormat", offer.Version),
            Body      = offer.Changelog,
            Severity  = MessageSeverity.Update,
            ShowToast = true,
            Actions   = [new MessageAction(Str.Get("Shell.Notifications.Update"), new AsyncRelayCommand(() => _updates.InstallAsync()), IsPrimary: true)],
        });
    }

    /// <summary>Commits the process to ending so an update's installer can replace its files: the single-instance guard is released for
    /// the new version, and every window closes so each saves its state and nothing locks the install folder. The last window closing
    /// then does not end the process before the updater has started the installer's script.</summary>
    private void HandOverToInstaller()
    {
        lifetime.IsUpdating = true;
        _singleInstance.Dispose();
        lifetime.CloseAll();
    }

    /// <summary>The installer did not start after every window closed, and nothing else will end the process: why is recorded, then it ends.</summary>
    private void StrandedMidUpdate(Exception ex)
    {
        _log.LogCritical(ex, "the installer did not start after every window closed; the app is exiting");
        _logging.Crash.Flush();
        Dispatcher.UIThread.Post(() => lifetime.Shutdown());
    }

    // ── Faults ────────────────────────────────────────────────────────────

    /// <summary>
    /// The last resort for a fault on the UI thread: logged, told, and handled so the shell stays open. A fault that keeps recurring —
    /// a layout or render fault throws again on every frame — is left unhandled and the process ends, which beats a live-locked shell
    /// writing the same trace hundreds of times a second.
    /// </summary>
    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var liveLock = _faultPolicy.Observe(e.Exception);
        _log.LogError(e.Exception, "unhandled on the UI thread");

        if (liveLock is { } locked)
        {
            _log.LogCritical("the fault above repeated {Repeats} times in {Seconds:F1}s. Handling it is what keeps it recurring, so the process is "
                           + "being allowed to terminate instead of live-locking.", locked.Repeats, locked.Span.TotalSeconds);
            e.Handled = false;
            return;
        }

        try
        {
            _host?.Inbox.Post(new NotificationItem
            {
                Title     = Str.Get("Shell.Notifications.FaultTitle"),
                Body      = Str.Get("Shell.Notifications.FaultBody"),
                Severity  = MessageSeverity.Error,
                ShowToast = true,
            });
        }
        catch { }

        e.Handled = true;
    }

    /// <summary>A fault on any thread but the UI one: recorded, so a background failure leaves a trace.</summary>
    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex) _log.LogCritical(ex, "unhandled on a background thread");
        _logging.Crash.Flush();   // the process is going down; a burst is not left uncounted
    }

    /// <summary>A faulted task nobody awaited, silent by default: logged, then marked observed, leaving behaviour unchanged.</summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log.LogError(e.Exception, "a faulted task nobody awaited");
        e.SetObserved();
    }

    /// <summary>The operating system is signing out or shutting down: recorded first, since what follows may be the process ended
    /// without an <see cref="End"/>.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
        => _log.LogInformation("Windows is ending the session ({Reason})", e.Reason);
}
