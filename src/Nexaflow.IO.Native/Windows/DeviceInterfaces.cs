using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.IO.Common.Hardware;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// The configuration manager's device interfaces: the present interfaces of a class, the devnode that owns one, and the name
/// Windows shows for it.
/// None of it needs privilege.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DeviceInterfaces
{
    static readonly Guid InstanceIdSet = new("78c34fc8-104a-4aca-9ea4-524d52996e57");
    static readonly Guid FriendlyNameSet = new("026e516e-b814-414b-83cd-856d6fef4822");
    const uint Success = 0, BufferSmall = 0x1A, Present = 0;

    /// <summary>Every present interface of <paramref name="interfaceClass"/>, as symbolic links.</summary>
    public static IReadOnlyList<string> Of(Guid interfaceClass)
    {
        while (true)
        {
            if (CM_Get_Device_Interface_List_SizeW(out uint length, ref interfaceClass, null, Present) != Success) return [];
            var buffer = new char[length];
            uint cr = CM_Get_Device_Interface_ListW(ref interfaceClass, null, buffer, length, Present);
            if (cr == BufferSmall) continue; // one arrived between the two calls
            return cr == Success ? new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        }
    }

    /// <summary>The device instance id of the devnode that owns <paramref name="interfacePath"/>, or null.</summary>
    public static string? InstanceIdOf(string interfacePath) => TextOf(interfacePath, new DevPropKey { FormatId = InstanceIdSet, PropertyId = 256 });

    /// <summary>The name Windows shows for the device that owns <paramref name="interfacePath"/>
    /// (DEVPKEY_DeviceInterface_FriendlyName), or null when it gives none.</summary>
    public static string? FriendlyNameOf(string interfacePath) => TextOf(interfacePath, new DevPropKey { FormatId = FriendlyNameSet, PropertyId = 2 });

    /// <summary>A string property of an interface, or null when it has none.</summary>
    static string? TextOf(string interfacePath, DevPropKey key)
    {
        uint size = 0;
        if (CM_Get_Device_Interface_PropertyW(interfacePath, ref key, out _, null, ref size, 0) != BufferSmall || size == 0) return null;
        var buffer = new byte[size];
        if (CM_Get_Device_Interface_PropertyW(interfacePath, ref key, out _, buffer, ref size, 0) != Success) return null;
        var text = System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
        return text.Length == 0 ? null : text;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DevPropKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_Interface_PropertyW(string deviceInterface, ref DevPropKey key, out uint type,
        [Out] byte[]? buffer, ref uint size, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceClass, string? deviceId, [Out] char[] buffer, uint length, uint flags);
}
