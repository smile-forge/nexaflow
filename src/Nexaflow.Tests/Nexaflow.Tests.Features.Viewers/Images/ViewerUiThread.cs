using Avalonia.Threading;
using Nexaflow.Features.Common;
using NSubstitute;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The app's UI thread, for a test driving the viewer: Avalonia's own, which the suite runs on a thread of its own
/// (<see cref="AvaloniaPlatform"/>) — so whatever the viewer marshals runs there, in order, as it does in the app, and the brushes,
/// bitmaps and theme it reads are read on the thread that owns them. An await begun there comes back there, as it does in the app,
/// so a view-model's own async work never runs beside the test driving it.
/// </summary>
internal sealed class ViewerUiThread : IDisposable
{
    private bool _disposed;

    public Task Run(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) { action(); return Task.CompletedTask; }
        // A frame asked for after the test is done is dropped, as a page's work is once its tab has closed.
        if (_disposed) return Task.CompletedTask;
        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    public T Invoke<T>(Func<T> read)
    {
        T value = default!;
        Run(() => value = read()).GetAwaiter().GetResult();
        return value;
    }

    /// <summary>
    /// Has <paramref name="shell"/> run a queued background task at once, off the thread that queued it as the app runs it, then say
    /// it is done — so a test reads what the task did as soon as the queueing call returns, and the task's own awaits never wait on
    /// the thread blocked for it.
    /// </summary>
    public static void RunQueuedTasksAtOnce(IShellServices shell) =>
        shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>?>(), Arg.Any<CancellationToken>()))
             .Do(call =>
             {
                 var task = call.Arg<IBackgroundTask>();
                 Task.Run(() => task.RunAsync(CancellationToken.None)).GetAwaiter().GetResult();
                 call.Arg<Action<bool>?>()?.Invoke(true);
             });

    public void Dispose() => _disposed = true;
}