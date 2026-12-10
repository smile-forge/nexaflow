using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Nexaflow.Shell;
using Nexaflow.Shell.Services;

namespace Nexaflow.Tests.Core;

/// <summary>
/// The suite's UI thread: Avalonia's, as the app runs it — the shell's application on the headless platform, drawing with Skia — on a
/// thread of its own running the dispatcher's loop, started once for the assembly (<see cref="TestConfigIsolation"/>). A test hands it
/// work and waits from its own thread, as a window hands the session work; what the work sets going runs there as the app's would.
/// </summary>
internal static class UiTurns
{
    /// <summary>Starts the suite's Avalonia, unless something already has: its services are the process's, so a thread of the session's
    /// own finds them too.</summary>
    public static void Start()
    {
        if (Application.Current is not null) return;
        using var started = new ManualResetEventSlim();
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<App>()
                          .UseSkia()
                          .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                          .SetupWithoutStarting();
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

    /// <summary>The suite's UI thread, as the session is handed it.</summary>
    public static IUiThread Ui => new AvaloniaUiThread(Dispatcher.UIThread);

    /// <summary>Runs <paramref name="body"/> on the UI thread and waits for it, failing the test with what it threw.</summary>
    public static void Run(Action body) => Dispatcher.UIThread.InvokeAsync(body).GetTask().GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="body"/> on the UI thread to its end, failing the test with what it threw; the dispatcher keeps turning
    /// while it awaits, so what it sets going comes due.</summary>
    public static void OnUi(Func<Task> body)
    {
        var done = Dispatcher.UIThread.InvokeAsync(body);
        if (Task.WhenAny(done, Task.Delay(TimeSpan.FromSeconds(30))).GetAwaiter().GetResult() != done)
            Assert.Fail("It did not finish within thirty seconds.");
        done.GetAwaiter().GetResult();
    }

    /// <summary>Waits, letting the UI thread turn, until <paramref name="condition"/> holds — failing, as not having <paramref name="happened"/>,
    /// after <paramref name="seconds"/>.</summary>
    public static async Task Until(Func<bool> condition, string happened = "it came about", int seconds = 5)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(25);
        Assert.IsTrue(condition(), $"{happened} within {seconds} seconds");
    }
}
