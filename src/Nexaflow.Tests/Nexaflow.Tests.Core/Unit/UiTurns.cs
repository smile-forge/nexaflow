using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>Work a test does on a UI thread of its own — a dispatcher, as the app's windows have — and waiting there for what it sets going.</summary>
internal static class UiTurns
{
    /// <summary>Runs <paramref name="body"/> on a dispatcher thread of its own, to its end, failing the test with what it threw.</summary>
    public static void OnUi(Func<Task> body)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            dispatcher.InvokeAsync(async () =>
            {
                try { await body(); }
                catch (Exception ex) { failed = ex; }
                finally { frame.Continue = false; }
            });
            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30))) Assert.Fail("It did not finish within thirty seconds.");
        if (failed is not null) ExceptionDispatchInfo.Capture(failed).Throw();
    }

    /// <summary>Waits, letting the UI thread turn, until <paramref name="condition"/> holds — failing after five seconds.</summary>
    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.IsTrue(condition(), "it came about within five seconds");
    }
}
