using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Avalonia;

/// <summary>
/// The one headless Avalonia session the assembly's tests run in, started before the first and ended after the last. It draws
/// with Skia, not the headless stub, so a face is read and set as the app reads and sets it, and a frame can be read back.
/// </summary>
[TestClass]
public static class AvaloniaSession
{
    private static HeadlessUnitTestSession? _session;

    [AssemblyInitialize]
    public static void Start(TestContext context)
    {
        // English from the source tree behind Str, so a test comparing with Str.Format(key, n) sees the sentence and its numbers
        // rather than the bare key.
        Str.Source = new EnglishStrings(EnglishStringTable.Load());

        // One Avalonia for the assembly, as an app has one: per test, every dispatch would start a platform (and a font manager)
        // of its own, and nothing a test read onto one would be there for the next.
        _session = HeadlessUnitTestSession.StartNew(typeof(TestApp), AvaloniaTestIsolationLevel.PerAssembly);
    }

    private sealed class EnglishStrings(IReadOnlyDictionary<string, string> strings) : ILocalizedStringSource
    {
        public string? Find(string key) => strings.GetValueOrDefault(key);
    }

    [AssemblyCleanup]
    public static void End() => _session?.Dispose();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread and waits for it.</summary>
    public static void Run(Action test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread and hands back what it answered.</summary>
    public static T Run<T>(Func<T> test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread, the dispatcher pumping while it awaits, and hands back what it answered.</summary>
    public static T Run<T>(Func<Task<T>> test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Waits until the UI thread has run everything queued on it, down to its idlest work.</summary>
    public static void Settle() => Session.Dispatch(async () =>
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.SystemIdle);
        return true;
    }, CancellationToken.None).GetAwaiter().GetResult();

    private static HeadlessUnitTestSession Session => _session ?? throw new InvalidOperationException("the headless session has not started");
}

/// <summary>
/// The application the session runs: no theme but the one a window needs to show its content, so what is drawn is the controls
/// under test and nothing a theme adds.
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

            // The layers a window's own theme gives it, by the name the window finds them by, so a popup opened in it — a hint, a
            // menu — has an overlay to open on.
            return new VisualLayerManager { Name = "PART_VisualLayerManager", Child = presenter }.RegisterInNameScope(scope);
        });

        Resources[typeof(Window)] = new ControlTheme(typeof(Window))
        {
            Setters = { new Setter(TemplatedControl.TemplateProperty, presents) },
        };
    }
}
