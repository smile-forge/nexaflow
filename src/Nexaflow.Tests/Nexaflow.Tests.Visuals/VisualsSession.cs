using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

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

        // As the app's session does: the zip handler is brought in the first time a path has to be read as an archive — a Word package
        // read where it stands — rather than registered before anything asks for it.
        VirtualFileSystem.Instance.HandlersFrom(static () => VirtualFileSystem.Instance.RegisterHandler(new ZipArchiveHandler()));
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

                // Made here, as the app's first window makes it: Avalonia makes its font manager when it is first asked for and holds nobody off
                // meanwhile, so two tests asking at once each make one, and the faces made known to the one let go of are found by no test after.
                _ = FontManager.Current;

                // What the UI thread throws while turning of its own accord — something a control posted — is kept to be reported to the
                // test it ran under (OnUi), or at the end of the run, rather than taking the process and every other test with it.
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                {
                    Faults.Enqueue(e.Exception);
                    e.Handled = true;
                };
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

    /// <summary>Runs <paramref name="test"/> on the UI thread and waits for it, failing the test with what it threw — or with what the UI
    /// thread threw meanwhile.</summary>
    public static void OnUi(Action test)
    {
        Dispatcher.UIThread.Invoke(test);
        Reported();
    }

    /// <summary>Runs <paramref name="test"/> on the UI thread and hands back what it answered, as <see cref="OnUi(Action)"/>.</summary>
    public static T OnUi<T>(Func<T> test)
    {
        var answer = Dispatcher.UIThread.Invoke(test);
        Reported();
        return answer;
    }

    /// <summary>What the UI thread threw while turning of its own accord, kept until a test or the end of the run reports it.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentQueue<Exception> Faults = new();

    /// <summary>Fails with whatever the UI thread threw and nobody has reported yet.</summary>
    private static void Reported()
    {
        var faults = new List<Exception>();
        while (Faults.TryDequeue(out var fault)) faults.Add(fault);
        if (faults.Count > 0) throw new AggregateException("the UI thread threw while this ran", faults);
    }

    /// <summary>Takes the stages down, and ends the run failed where the UI thread threw something no test reported.</summary>
    [AssemblyCleanup]
    public static void End()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            foreach (var stage in Stages) stage.Close();
            Stages.Clear();
        });
        Reported();
    }

    /// <summary>
    /// <paramref name="control"/> put on a stage of its own — in an offscreen window, shown, so it stands in a visual tree as a control on a
    /// page does — for a test that measures, lays or pictures it alone. The stage never measures or arranges it: what the test asks of it
    /// is what it is laid to, and stays so when something in it asks to be laid again. The stage stays up until the run ends.
    /// </summary>
    public static T Staged<T>(T control) where T : Control
    {
        if (control.Parent is Stage) return control;

        var stage = new Window
        {
            Content = new Stage { Children = { control } },
            ShowActivated = false,
            WindowDecorations = WindowDecorations.None,
            Position = new PixelPoint(-20000, -20000),
            Width = 10,
            Height = 10,
        };
        stage.Show();
        Stages.Add(stage);
        return control;
    }

    /// <summary>Every stage put up, taken down when the run ends.</summary>
    private static readonly List<Window> Stages = [];

    /// <summary>A panel that holds what stands on it without laying it: whoever holds the control lays it.</summary>
    private sealed class Stage : Panel
    {
        protected override Size MeasureOverride(Size availableSize) => default;

        protected override Size ArrangeOverride(Size finalSize) => finalSize;
    }

    /// <summary><paramref name="control"/> taken off the stage it stands on, if it stands on one — for a test that puts it in something of its own.</summary>
    public static T Unstaged<T>(T control) where T : Control
    {
        if (control.Parent is Stage stage) stage.Children.Remove(control);
        return control;
    }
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

        // Text is laid off the UI thread here too — a test's own thread, a layout made in the background — and the theme answers only its own.
        AvaloniaStyles.FollowTheme(this);
    }
}
