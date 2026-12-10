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

namespace Nexaflow.Tests.Visuals;

/// <summary>
/// Assembly-wide set-up for the visuals suite: English from the source tree behind <c>Str</c>, so a test that compares with
/// <c>Str.Format(key, n)</c> sees the sentence and its numbers rather than the bare key; and Avalonia, started once for the process
/// as the app starts it — headless, but drawing with Skia, so a face is read and text is set in it exactly as the app does.
/// <para>
/// Its services are the process's, so a test laying content out on a thread of its own (<see cref="UiThread"/>, the medium's
/// <c>OnThisThread</c>) finds them; its UI thread is a thread of its own running the dispatcher's loop, as the app's does, and what
/// is a control — a text surface in a window — is made and driven there (<see cref="OnUi"/>).
/// </para>
/// </summary>
[TestClass]
public static class VisualsSession
{
    [AssemblyInitialize]
    public static void Init(TestContext _)
    {
        Str.Source = new Table(EnglishStringTable.Load());
        Start();
    }

    private sealed class Table(IReadOnlyDictionary<string, string> strings) : ILocalizedStringSource
    {
        public string? Find(string key) => strings.GetValueOrDefault(key);
    }

    private static void Start()
    {
        if (Application.Current is not null) return;
        using var started = new ManualResetEventSlim();
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                VisualsApp.BuildAvaloniaApp().SetupWithoutStarting();
            }
            catch (Exception e)
            {
                failure = e;
                return;
            }
            finally
            {
                started.Set();
            }
            Dispatcher.UIThread.MainLoop(CancellationToken.None);
        }) { IsBackground = true, Name = "Avalonia UI" };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        started.Wait();
        if (failure is not null) throw new InvalidOperationException("Avalonia could not be started for the suite.", failure);
    }

    /// <summary>Runs <paramref name="test"/> on the UI thread and waits for it, failing the test with what it threw.</summary>
    public static void OnUi(Action test) => Dispatcher.UIThread.Invoke(test);

    /// <summary>Runs <paramref name="test"/> on the UI thread and hands back what it answered.</summary>
    public static T OnUi<T>(Func<T> test) => Dispatcher.UIThread.Invoke(test);
}

/// <summary>
/// The application the suite's Avalonia runs: no theme but the one a window needs to show its content, so what is drawn is what is
/// under test and nothing a theme adds.
/// </summary>
public sealed class VisualsApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<VisualsApp>()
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
