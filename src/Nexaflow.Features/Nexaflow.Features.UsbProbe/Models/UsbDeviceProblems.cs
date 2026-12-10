using Nexaflow.IO.Usb.Browsing;
using Nexaflow.IO.Usb.Descriptors;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.Localization;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>What is wrong with a device, as its Diagnostics tab lists it.</summary>
public static class UsbDeviceProblems
{
    /// <summary>
    /// What Windows and the inventory found, the device's own problem code and each function's, what its configuration
    /// descriptors broke, strings it would not give, and whether it is asleep.
    /// </summary>
    public static IReadOnlyList<string> Of(UsbDeviceNode device, UsbLocation? location, UsbBrowser browser)
    {
        var problems = new List<string>(device.Diagnostics);
        if (UsbProblemCodes.Describe(device.Driver.ProblemCode) is { } own) problems.Add(Str.Format("UsbProbe.Device.Problem.Device", own));
        foreach (var function in device.Functions)
            if (function.InstanceId != device.InstanceId && UsbProblemCodes.Describe(function.Driver.ProblemCode) is { } problem)
                problems.Add(Str.Format("UsbProbe.Device.Problem.Function", UsbFunctionCoverage.FunctionLabel(device, function.InstanceId), problem));
        if (location is not null)
            foreach (var configuration in browser.Children(location).Where(c => c.Kind == UsbLocationKind.Configuration))
                problems.AddRange(configuration.Map?.Problems ?? []);
        if (!device.Strings.Complete) problems.Add(Str.Get("UsbProbe.Device.Problem.Strings"));
        if (device.Power is UsbPowerState.D2 or UsbPowerState.D3) problems.Add(Str.Get("UsbProbe.Device.Problem.Asleep"));
        return problems;
    }
}
