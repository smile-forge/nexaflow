using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.IO.Common.Hardware;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// Windows telling of a device interface of one class arriving or going (CM_Register_Notification with a device-interface
/// filter). Its callbacks come on a system thread pool thread and must not block, so this only says that something changed;
/// the listener looks again. Disposing waits for a callback under way to finish.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DeviceInterfaceWatch : IDisposable
{
    private const uint FilterTypeDeviceInterface = 0;
    private const uint ActionInterfaceArrival = 0, ActionInterfaceRemoval = 1;

    private readonly Action _changed;
    private readonly Callback _callback;
    private IntPtr _registration;

    public DeviceInterfaceWatch(Guid interfaceClass, Action changed)
    {
        _changed  = changed;
        _callback = OnNotification;   // held, so the collector never frees what the system calls back into
        var filter = new Filter { Size = (uint)Marshal.SizeOf<Filter>(), FilterType = FilterTypeDeviceInterface, ClassGuid = interfaceClass };
        uint cr = CM_Register_Notification(ref filter, IntPtr.Zero, _callback, out _registration);
        if (cr != 0) throw new InvalidOperationException($"CM_Register_Notification failed: CR 0x{cr:X2}");
    }

    private uint OnNotification(IntPtr notification, IntPtr context, uint action, IntPtr data, uint size)
    {
        // An exception escaping an unmanaged callback ends the process, so nothing leaves this method.
        try
        {
            if (action is ActionInterfaceArrival or ActionInterfaceRemoval) _changed();
        }
        catch (Exception)
        {
            // a notification lost here is recovered by the next one
        }
        return 0; // ERROR_SUCCESS
    }

    public void Dispose()
    {
        if (_registration == IntPtr.Zero) return;
        CM_Unregister_Notification(_registration);
        _registration = IntPtr.Zero;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint Callback(IntPtr notification, IntPtr context, uint action, IntPtr data, uint size);

    /// <summary>CM_NOTIFY_FILTER for an interface class: its header, then the class in the union's first bytes, the union being
    /// as wide as its largest member (a 200-character instance id).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 416)]
    private struct Filter
    {
        [FieldOffset(0)]  public uint Size;
        [FieldOffset(4)]  public uint Flags;
        [FieldOffset(8)]  public uint FilterType;
        [FieldOffset(12)] public uint Reserved;
        [FieldOffset(16)] public Guid ClassGuid;
    }

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Register_Notification(ref Filter filter, IntPtr context, Callback callback, out IntPtr notification);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Unregister_Notification(IntPtr notification);
}
