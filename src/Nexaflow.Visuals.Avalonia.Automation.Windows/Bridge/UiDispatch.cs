using Avalonia.Automation;
using Avalonia.Threading;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

/// <summary>
/// Every question UI Automation asks, answered on Avalonia's UI thread — the only thread a peer may be read on. UI Automation
/// calls from threads of its own; such a call waits for the UI thread to answer it. A call already on the UI thread (an
/// in-process client, a test, a window procedure) is answered where it stands, so it can never wait on itself.
///
/// <para>
/// The question is a static function of a state, so asking from the UI thread costs no allocation; only a call from another
/// thread pays for the hop. A disabled element's refusal (<see cref="ElementNotEnabledException"/>) leaves as UI Automation's
/// own <c>UIA_E_ELEMENTNOTENABLED</c>.
/// </para>
/// </summary>
internal static class UiDispatch
{
    /// <summary><paramref name="read"/>'s answer for <paramref name="state"/>, read on the UI thread.</summary>
    public static T Read<TState, T>(TState state, Func<TState, T> read)
    {
        var ui = Dispatcher.UIThread;

        return ui.CheckAccess() ? Answer(state, read) : ui.Invoke(() => Answer(state, read), DispatcherPriority.Send);
    }

    /// <summary><paramref name="act"/> done for <paramref name="state"/> on the UI thread, waited for.</summary>
    public static void Run<TState>(TState state, Action<TState> act)
    {
        var ui = Dispatcher.UIThread;

        if (ui.CheckAccess()) Do(state, act);
        else ui.Invoke(() => Do(state, act), DispatcherPriority.Send);
    }

    private static T Answer<TState, T>(TState state, Func<TState, T> read)
    {
        try
        {
            return read(state);
        }
        catch (ElementNotEnabledException refused)
        {
            throw UiaErrors.NotEnabled(refused.Message);
        }
    }

    private static void Do<TState>(TState state, Action<TState> act)
    {
        try
        {
            act(state);
        }
        catch (ElementNotEnabledException refused)
        {
            throw UiaErrors.NotEnabled(refused.Message);
        }
    }
}
