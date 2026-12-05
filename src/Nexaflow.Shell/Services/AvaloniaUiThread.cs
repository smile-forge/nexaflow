using Avalonia.Threading;

namespace Nexaflow.Shell.Services;

/// <summary>The UI thread as Avalonia runs it: the dispatcher every window of this app is drawn on.</summary>
public sealed class AvaloniaUiThread(Dispatcher dispatcher) : IUiThread
{
    /// <summary>The dispatcher, for the Avalonia pieces bound to one: a dispatcher timer, a window's own work.</summary>
    internal Dispatcher Dispatcher { get; } = dispatcher;

    public bool IsCurrent => Dispatcher.CheckAccess();

    public void Run(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.Invoke(action);
    }

    public T Run<T>(Func<T> func) => Dispatcher.CheckAccess() ? func() : Dispatcher.Invoke(func);

    public Task RunAsync(Action action)
    {
        if (Dispatcher.CheckAccess()) { action(); return Task.CompletedTask; }
        return Dispatcher.InvokeAsync(action).GetTask();
    }

    public Task<T> RunAsync<T>(Func<Task<T>> action)
        => Dispatcher.CheckAccess() ? action() : Dispatcher.InvokeAsync(action);

    public void Post(Action action) => Dispatcher.Post(action, DispatcherPriority.Normal);

    public void PostInBackground(Action action) => Dispatcher.Post(action, DispatcherPriority.Background);

    public IUiTimer CreateTimer(TimeSpan interval, Action tick, UiTimerPriority priority, bool once)
        => new AvaloniaUiTimer(Dispatcher, interval, tick, priority, once);
}
