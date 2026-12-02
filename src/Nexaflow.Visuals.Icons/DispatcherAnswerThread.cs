using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Icons;

/// <summary>A WPF thread as the shell's answers are handed to it: behind its input and layout, one instance per dispatcher.</summary>
public sealed class DispatcherAnswerThread : IAnswerThread
{
    private static readonly ConditionalWeakTable<Dispatcher, DispatcherAnswerThread> Threads = new();

    private readonly Dispatcher _dispatcher;

    private DispatcherAnswerThread(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>The one answer thread of <paramref name="dispatcher"/>.</summary>
    public static DispatcherAnswerThread For(Dispatcher dispatcher) => Threads.GetValue(dispatcher, static d => new DispatcherAnswerThread(d));

    public void Post(Action action) => _dispatcher.InvokeAsync(action, DispatcherPriority.Background);
}
