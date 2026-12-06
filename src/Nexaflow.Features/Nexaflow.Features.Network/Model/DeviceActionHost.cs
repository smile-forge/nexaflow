using Nexaflow.Features.Common;
using Nexaflow.IO.Network.Actions;
using Nexaflow.IO.Network.Adapters;
using Nexaflow.IO.Network.Guard;
using Nexaflow.IO.Network.Probes;
using Nexaflow.Localization;

namespace Nexaflow.Features.Network.Model;

/// <summary>
/// What an action is handed, and the only place the shell shows through.
/// </summary>
/// <remarks>
/// Granted by the page rather than found by the action, which is the containment the probes get too: an action reaches the
/// wire through the guard and the desktop through one method, and has no route to either besides what is on this object.
/// What it logs goes to <paramref name="say"/>, on the UI thread.
/// </remarks>
internal sealed class DeviceActionHost(IGuardedTransport transport, IReadOnlyList<NetworkAdapterInfo> adapters,
                                       IShellServices shell, Action<string> say)
    : IDeviceActionHost, IProbeLog
{
    public IGuardedTransport Transport => transport;
    public IReadOnlyList<NetworkAdapterInfo> Adapters => adapters;
    public IProbeLog Log => this;

    // "Html" by name rather than by reference: a feature may not reference another feature, and a page kind is the string
    // the shell resolves one by.
    public Task OpenAsync(string url, CancellationToken ct)
        => shell.RunOnUiAsync(() => shell.OpenTab("Html", new Dictionary<string, string> { ["path"] = url }));

    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct)
        => shell.ConfirmAsync(title, message, ct);

    void IProbeLog.Info(string m) => Say(m);
    void IProbeLog.Warn(string m) => Say(Str.Format("Network.Log.WarningFormat", m));
    void IProbeLog.Error(string m, Exception? ex)
        => Say(ex is null
            ? Str.Format("Network.Log.ErrorFormat", m)
            : Str.Format("Network.Log.ErrorDetailFormat", m, ex.Message));

    private void Say(string m) => shell.RunOnUiAsync(() => say(m));
}
