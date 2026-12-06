using Avalonia.Threading;

using Nexaflow.Features.Common;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Services;

/// <summary>
/// The shell's timers, as a view-model sees them: a timer repeats until stopped, a delay runs once each time it is started, and
/// neither ticks once disposed. They run on the session's UI dispatcher, which turns while each test waits.
/// </summary>
[TestClass]
[CoversNode("shell-ui-timers")]
public class AvaloniaUiTimerTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(20);

    [TestMethod]
    public void ATimer_RepeatsUntilStopped() => HeadlessShell.RunAsync(async () =>
    {
        var ticks = 0;
        using var timer = new AvaloniaUiTimer(Dispatcher.UIThread, Short, () => ticks++, UiTimerPriority.Background, once: false);

        await Task.Delay(100);
        Assert.AreEqual(0, ticks, "made stopped");

        timer.Start();
        await Task.Delay(200);
        Assert.IsTrue(ticks >= 2, $"ticked {ticks} time(s)");
        Assert.IsTrue(timer.IsRunning);

        timer.Stop();
        var stoppedAt = ticks;
        await Task.Delay(100);
        Assert.AreEqual(stoppedAt, ticks);
    });

    [TestMethod]
    public void ADelay_RunsOnceEachTimeItIsStarted() => HeadlessShell.RunAsync(async () =>
    {
        var runs = 0;
        using var delay = new AvaloniaUiTimer(Dispatcher.UIThread, Short, () => runs++, UiTimerPriority.Background, once: true);

        delay.Restart();
        await Task.Delay(200);
        Assert.AreEqual(1, runs);
        Assert.IsFalse(delay.IsRunning, "it stops before it runs");

        delay.Restart();
        await Task.Delay(200);
        Assert.AreEqual(2, runs);
    });

    [TestMethod]
    public void ADisposedTimer_NeverTicksAgain() => HeadlessShell.RunAsync(async () =>
    {
        var ticks = 0;
        var timer = new AvaloniaUiTimer(Dispatcher.UIThread, Short, () => ticks++, UiTimerPriority.Render, once: false);
        timer.Start();
        timer.Dispose();

        timer.Start();
        await Task.Delay(150);

        Assert.AreEqual(0, ticks);
        Assert.IsFalse(timer.IsRunning);
    });
}
