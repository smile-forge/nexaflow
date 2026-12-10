using System.Collections.ObjectModel;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Localization;
using Nexaflow.Session.Models;
using Nexaflow.Session.Services;
using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// The ticker's line. One wider than the ticker scrolls by an animation of its own transform, played a pass at a time on the
/// line that wears it; a scroll started any other way faults its task, unseen until a finalizer reports it, and takes the app
/// down — so what is pinned is that scrolling starts and leaves no faulted task behind. A line that fits sits still.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("chrome-activity-ticker")]
public class ActivityTickerTests
{
    private static (Window Window, TextBlock Line) Showing(string description, double width)
    {
        var ticker = new ActivityTicker { Width = width, ItemsSource = new ObservableCollection<BackgroundTask> { new() { Description = description } } };
        var window = new Window { Width = 600, Height = 100, Content = ticker };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return (window, ticker.GetVisualDescendants().OfType<TextBlock>().Single());
    }

    [TestMethod]
    public void ALineWiderThanTheTicker_StartsScrolling_WithoutAFaultedTask() => HeadlessShell.Run(() =>
    {
        var faults = new List<Exception>();
        EventHandler<UnobservedTaskExceptionEventArgs> seen = (_, e) => { faults.Add(e.Exception); e.SetObserved(); };
        TaskScheduler.UnobservedTaskException += seen;
        try
        {
            var (window, line) = Showing("Gathering system information from every probe this machine answers", width: 60);
            for (var frame = 0; frame < 10; frame++) AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();

            Assert.IsInstanceOfType<TranslateTransform>(line.RenderTransform, "the line scrolls by its own transform");
            window.Close();

            // A task that faulted and was dropped is reported only once it is collected.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= seen;
        }

        Assert.AreEqual(0, faults.Count, string.Join("\n", faults.Select(f => f.InnerException?.ToString() ?? f.ToString())));
    });

    [TestMethod]
    public void ALineThatFits_SitsStill() => HeadlessShell.Run(() =>
    {
        var (window, line) = Showing("Idle", width: 400);

        Assert.AreEqual(0, ((TranslateTransform)line.RenderTransform!).X);
        window.Close();
    });

    [TestMethod]
    public void TheIdleLineReadsIdle_EvenWhenTheManagerWasBuiltBeforeTheStringTable() => HeadlessShell.Run(() =>
    {
        var english = Str.Source;
        try
        {
            Str.Source = null;   // startup builds the manager before the language is chosen
            var tasks = new BackgroundActivityManager(new AvaloniaUiThread(Dispatcher.UIThread)).Tasks;
            Str.Source = english;

            Assert.AreEqual("✓ Idle", Shown(tasks));
        }
        finally { Str.Source = english; }
    });

    [TestMethod]
    public void TheIdleLineIsInTheLanguageOfTheWindowShowingIt() => HeadlessShell.Run(() =>
    {
        var english = Str.Source;
        var tasks   = new BackgroundActivityManager(new AvaloniaUiThread(Dispatcher.UIThread)).Tasks;
        try
        {
            // A language switch restarts the window, not the app's task list: the fresh window's ticker words it anew.
            Str.Source = new French();
            Assert.AreEqual("✓ Inactif", Shown(tasks));
        }
        finally { Str.Source = english; }
    });

    [TestMethod]
    public void ARunningTaskShowsItsOwnDescription() => HeadlessShell.Run(() =>
    {
        var manager = new BackgroundActivityManager(new AvaloniaUiThread(Dispatcher.UIThread));
        manager.StartActivity("Extracting images");

        Assert.AreEqual("⟳ Extracting images", Shown(manager.Tasks));
    });

    /// <summary>The text a ticker over <paramref name="tasks"/> draws, as a freshly opened window's does.</summary>
    private static string Shown(ObservableCollection<BackgroundTask> tasks)
    {
        var ticker = new ActivityTicker { Width = 600, ItemsSource = tasks };
        var window = new Window { Width = 600, Height = 100, Content = ticker };
        window.Show();
        try { return ticker.GetVisualDescendants().OfType<TextBlock>().Single().Text ?? ""; }
        finally { window.Close(); }
    }

    private sealed class French : ILocalizedStringSource
    {
        public string? Find(string key) => key == "Shell.BackgroundTasks.Idle" ? "Inactif" : null;
    }
}
