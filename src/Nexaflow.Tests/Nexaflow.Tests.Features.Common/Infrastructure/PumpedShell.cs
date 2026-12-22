using System;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using NSubstitute;

namespace Nexaflow.Tests.Features.Infrastructure;

/// <summary>
/// A substitute shell's UI thread, where a test has one: the thread of the <see cref="AsyncPump"/> it was made on.
/// </summary>
public static class PumpedShell
{
    /// <summary>
    /// Has <paramref name="shell"/> run what it is handed for the UI on the pump this is called in — in its turn, as the app's dispatcher
    /// takes it, whichever thread handed it over — or at once, where there is no pump.
    /// </summary>
    public static void RunUiWorkHere(this IShellServices shell)
    {
        var home = SynchronizationContext.Current;
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call =>
        {
            var work = call.Arg<Action>();
            return InTurn(home, () => { work(); return Task.FromResult(true); });
        });
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => InTurn(home, call.Arg<Func<Task<bool>>>()));
    }

    private static Task<T> InTurn<T>(SynchronizationContext? home, Func<Task<T>> work)
    {
        if (home is null || home == SynchronizationContext.Current) return work();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        home.Post(async _ =>
        {
            try { done.SetResult(await work()); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        return done.Task;
    }
}
