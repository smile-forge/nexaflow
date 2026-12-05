using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// The one headless Avalonia session the assembly's tests run in, started before the first and ended after the last. Its UI
/// thread runs a test's body; between bodies it waits for the next, pumping nothing — so a test about calls from another thread
/// keeps the UI thread pumping by awaiting them (<see cref="RunPumping"/>).
/// </summary>
[TestClass]
public static class AvaloniaSession
{
    private static HeadlessUnitTestSession? _session;

    [AssemblyInitialize]
    public static void Start(TestContext context) =>
        _session = HeadlessUnitTestSession.StartNew(typeof(TestApp), AvaloniaTestIsolationLevel.PerAssembly);

    [AssemblyCleanup]
    public static void End() => _session?.Dispose();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread and waits for it.</summary>
    public static void Run(Action test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread and hands back what it answered.</summary>
    public static T Run<T>(Func<T> test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Runs <paramref name="test"/> on the session's UI thread, which pumps its dispatcher while the test awaits — so work the
    /// test hands another thread can call back onto the UI thread and be answered.
    /// </summary>
    public static void RunPumping(Func<Task> test) => Session.Dispatch(async () =>
    {
        await test();
        return true;
    }, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Runs everything queued on the UI thread, down to its idlest work — a press UI Automation queued, say.</summary>
    public static void Settle() => Dispatcher.UIThread.RunJobs(DispatcherPriority.SystemIdle);

    private static HeadlessUnitTestSession Session => _session ?? throw new InvalidOperationException("the headless session has not started");
}

/// <summary>
/// The application the session runs: no theme but the one a window needs to show its content, so what the bridge reads is the
/// controls under test and nothing a theme adds.
/// </summary>
public sealed class TestApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public override void Initialize()
    {
        var presents = new FuncControlTemplate<Window>((window, scope) =>
        {
            var presenter = new ContentPresenter { Name = "PART_ContentPresenter" };
            presenter.Bind(ContentPresenter.ContentProperty, window.GetObservable(ContentControl.ContentProperty));

            return new VisualLayerManager { Name = "PART_VisualLayerManager", Child = presenter }.RegisterInNameScope(scope);
        });

        Resources[typeof(Window)] = new ControlTheme(typeof(Window))
        {
            Setters = { new Setter(TemplatedControl.TemplateProperty, presents) },
        };
    }
}
