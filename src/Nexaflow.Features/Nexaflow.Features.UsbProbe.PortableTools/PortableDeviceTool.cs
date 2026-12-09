using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Icons;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Hardware;
using Nexaflow.IO.Usb.Descriptors;
using Nexaflow.IO.Usb.Diagnostics;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Tools;
using Nexaflow.Localization;
using Nexaflow.Plugins;

namespace Nexaflow.Features.UsbProbe.PortableTools;

/// <summary>
/// Offers a files tool for every function a phone or camera shares its storage through: MTP (or PTP, which MTP extends)
/// — the still-image class, Windows' MTP drivers, or a portable device Windows made of the function.
/// </summary>
[Subfeature("usbprobe", "portable",
    DisplayName = "Phone and camera files",
    Description = "Opens what a phone or camera shares over MTP in a file browser tab, where its files are copied, renamed and deleted as anywhere else.",
    Order = 1)]
public sealed class PortableToolProvider : IUsbToolProvider
{
    static readonly HashSet<string> MtpServices = new(StringComparer.OrdinalIgnoreCase) { "WUDFWpdMtp", "WpdUsb", "WUDFWpdFs" };

    readonly Func<string, IReadOnlyList<string>> _interfacesOf;

    public PortableToolProvider() : this(PortableDevices.InterfacesOf) { }

    /// <param name="interfacesOf">The portable-device interface paths Windows gives a devnode.</param>
    internal PortableToolProvider(Func<string, IReadOnlyList<string>> interfacesOf) => _interfacesOf = interfacesOf;

    public Uri Templates { get; } = new("/Nexaflow.Features.UsbProbe.PortableTools;component/Views/PortableTemplates.xaml", UriKind.Relative);

    public IReadOnlyList<IUsbTool> Offer(UsbDeviceNode device, IUsbToolHost host) =>
    [
        .. device.Functions
            .Where(f => f.Mode != UsbFunctionMode.CompositeParent)
            .Where(f => MtpServices.Contains(f.Driver.Service ?? "")
                     || device.Speaks(f, UsbClassCodes.Image)
                     || f.Children.Any(c => string.Equals(c.ClassName, "WPD", StringComparison.OrdinalIgnoreCase)))
            .Select(f => new PortableDeviceTool(f, host, _interfacesOf)),
    ];
}

/// <summary>
/// A phone's or camera's files over MTP. Windows makes a portable device of the function, and the app finds it as a location of its
/// own (<see cref="PortableDevices"/>), so the tile opens that location in a file browser tab — browsed, copied to and from, renamed
/// and deleted as any folder is, by the person and by the assistant's file tools alike — and says where it is.
/// </summary>
/// <remarks>
/// A phone shares nothing while it is locked or set to charge only, and its USB device does not change when it is unlocked —
/// only what it shares over MTP does; the browser tab follows the device's own events and shows its storage when it is.
/// </remarks>
public sealed partial class PortableDeviceTool : ObservableObject, IUsbTool, IUsbToolDebugDetails
{
    readonly UsbFunctionNode _function;
    readonly IUsbToolHost _host;
    readonly Func<string, IReadOnlyList<string>> _interfacesOf;

    internal PortableDeviceTool(UsbFunctionNode function, IUsbToolHost host, Func<string, IReadOnlyList<string>> interfacesOf)
    {
        _function = function;
        _host = host;
        _interfacesOf = interfacesOf;
        _status = Str.Get("PortableTools.Status.NotRead");
    }

    public string ToolId => "usb.portable";
    public string Key => $"{ToolId}:{_function.InstanceId}";
    public string Title => Str.Get("PortableTools.Title");
    public IconRef Icon => IconRef.Fluent("phone");
    public string Description => Str.Get("PortableTools.Description");
    public string? FunctionInstanceId => _function.InstanceId;
    public UsbToolSize Size => UsbToolSize.Wide;
    public bool IsBusy => false;

    /// <summary>Where the device's files are on the file system (<c>::wpd-…\</c>); null until the tile is opened, or when Windows has
    /// made no portable device of the function.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(OpenFilesCommand))] private string? _location;

    /// <summary>Why there is no location: Windows has not made a portable device of the function.</summary>
    [ObservableProperty] private string? _note;

    [ObservableProperty] private string _status;

    /// <summary>The devnodes a portable device may hang from: the function, and the WPD devnodes Windows made of it.</summary>
    IEnumerable<string> SharingDevnodes() =>
        new[] { _function.InstanceId }.Concat(_function.Children.Where(c => c.ClassName is "WPD").Select(c => c.InstanceId));

    /// <summary>The devnode that owns the device's portable-device interface — the one its location is named by — or null.</summary>
    string? OwningDevnode() => SharingDevnodes().FirstOrDefault(id => _interfacesOf(id).Count > 0);

    public async Task ActivateAsync(CancellationToken ct)
    {
        var owner = await Task.Run(OwningDevnode, ct);
        await _host.RunOnUiAsync(() =>
        {
            Location = owner is null ? null : VirtualMount.RootFor(PortableDevices.LocationIdOf(owner));
            Note = owner is null ? Str.Get("PortableTools.Note.NoDevice") : null;
            Status = Location is { } at ? Str.Format("PortableTools.Status.Ready", at) : Note!;
        });
    }

    /// <summary>Nothing here is live.</summary>
    public void Deactivate() { }

    bool CanOpenFiles() => Location is not null;

    /// <summary>Opens the device's files in a file browser tab.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFiles))]
    void OpenFiles()
    {
        if (Location is { } at) _host.OpenPath(at);
    }

    // ── The agent ──────────────────────────────────────────────────────────────────────────────────────────

    public string Describe() => Location is { } at
        ? $"The device's files are at {at}: every file tool reads, copies and changes them there, a storage (internal storage, an SD card) to each top folder. A locked phone shares nothing until it is unlocked and set to File transfer."
        : Note ?? "Not opened yet: open the tile or run find_files.";

    public IReadOnlyList<UsbToolOperation> Operations =>
    [
        new("find_files", "Finds where the device's files are on the file system, for the file tools to reach them.", false, [],
            async (_, ct) =>
            {
                await ActivateAsync(ct);
                return Describe();
            }),
    ];

    /// <summary>The portable-device interfaces Windows gave the function's devnodes, and the location they are.</summary>
    public async Task<JsonObject> DebugDetailsAsync(UsbDebugMask mask, CancellationToken ct)
    {
        var interfaces = await Task.Run(() => SharingDevnodes().SelectMany(_interfacesOf).ToList(), ct);
        var owner = await Task.Run(OwningDevnode, ct);
        return new JsonObject
        {
            ["devicePaths"] = new JsonArray([.. interfaces.Select(p => (JsonNode?)mask.Text(p))]),
            ["location"] = owner is null ? null : mask.Text(PortableDevices.LocationIdOf(owner)),
        };
    }

    public void Dispose() { }
}
