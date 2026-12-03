using System.Runtime.CompilerServices;
using Avalonia.Threading;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>An Avalonia UI thread as the shell's answers are handed to it: behind its input and layout, one instance per dispatcher.</summary>
public sealed class DispatcherAnswerThread : IAnswerThread
{
    private static readonly ConditionalWeakTable<Dispatcher, DispatcherAnswerThread> Threads = new();

    private readonly Dispatcher _dispatcher;

    private DispatcherAnswerThread(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>The one answer thread of <paramref name="dispatcher"/>.</summary>
    public static DispatcherAnswerThread For(Dispatcher dispatcher) => Threads.GetValue(dispatcher, static d => new DispatcherAnswerThread(d));

    public void Post(Action action) => _dispatcher.Post(action, DispatcherPriority.Background);
}
