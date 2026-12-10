using Nexaflow.IO.Usb.Descriptors;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Tools;
using Nexaflow.Localization;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>A function no live tool covers, with what it is and why nothing here talks to it.</summary>
public sealed record UsbUncoveredFunction(string Name, string ClassName, string Guidance);

/// <summary>Which of a device's functions its tools reach, and how a function is named where the device has several.</summary>
public static class UsbFunctionCoverage
{
    /// <summary>The functions no tool works with — hubs and usbccgp's split aside, which are plumbing, and driver tools aside,
    /// which change how a function is reached but use it no more than before.</summary>
    public static IReadOnlyList<UsbUncoveredFunction> Uncovered(UsbDeviceNode device, IEnumerable<IUsbTool> tools)
    {
        var claimed = tools.Where(t => t is not IUsbDriverTool).Select(t => t.FunctionInstanceId).ToList();
        bool wholeDevice = claimed.Contains(null);
        var set = claimed.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var uncovered = new List<UsbUncoveredFunction>();
        foreach (var function in device.Functions)
        {
            if (function.Mode == UsbFunctionMode.CompositeParent || set.Contains(function.InstanceId)) continue;
            if (wholeDevice && device.Functions.Count == 1) continue;
            var cls = device.ClassOf(function);
            if (cls.Class == UsbClassCodes.Hub) continue;
            uncovered.Add(new UsbUncoveredFunction(FunctionLabel(device, function.InstanceId) ?? cls.Name, cls.Name,
                UsbClassGuidance.For(cls, function.Mode, function.Driver.Service)));
        }
        return uncovered;
    }

    /// <summary>"Speakers · interfaces 1, 2" — a function as the Interfaces tab would point at it.</summary>
    public static string? FunctionLabel(UsbDeviceNode device, string? functionInstanceId)
    {
        if (functionInstanceId is null || device.Function(functionInstanceId) is not { } function) return null;
        string name = function.Name ?? device.ClassOf(function).Name;
        return function.FunctionInterface is null
            ? name
            : Str.Format("UsbProbe.Device.Function.Interfaces", name, string.Join(", ", function.InterfaceNumbers));
    }

    /// <summary>
    /// Which part of the device a tile works through — said only where the device has several, so two tiles of one kind can be
    /// told apart. A device that is one function is all the tile could mean, and its title says what that is.
    /// </summary>
    public static string? TileFunctionLabel(UsbDeviceNode device, string? functionInstanceId) =>
        functionInstanceId is not null && device.Function(functionInstanceId) is { FunctionInterface: not null }
            ? FunctionLabel(device, functionInstanceId)
            : null;
}
