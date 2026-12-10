using Nexaflow.IO.Usb.Naming;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>
/// The monthly look for a newer usb.ids, as Options → USB allows it. A newer copy is announced by the store itself
/// (<see cref="UsbIdsStore.Changed"/>), which every page showing names listens to; what is left to say here is a failure.
/// </summary>
public sealed class UsbNamesUpkeep(UsbIdsStore names, UsbProbeConfig config)
{
    /// <summary>Looks for a newer copy when the setting allows it and the last look is old enough; the failure's message when
    /// it failed, null otherwise — not due, nothing newer, or adopted.</summary>
    public async Task<string?> CheckIfDueAsync(CancellationToken ct)
    {
        if (!config.CheckDeviceNamesMonthly || !names.IsCheckDue()) return null;
        var result = await names.UpdateAsync(ct).ConfigureAwait(false);
        return result.Outcome == UsbIdsUpdateOutcome.Failed ? result.Message : null;
    }
}
