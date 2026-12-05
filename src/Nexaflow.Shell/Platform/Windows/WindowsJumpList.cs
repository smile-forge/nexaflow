using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.Localization;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// The taskbar's jump list: a "Workspaces" category with one task per workspace, each launching the app with
/// <c>--context "Name"</c> so it opens straight into that workspace. Built through the shell's own destination list, which is
/// what WPF's jump list wraps.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsJumpList : IJumpList
{
    private const string CategoryName = "Workspaces";

    public void Publish(IReadOnlyList<Workspace> workspaces)
    {
        if (Environment.ProcessPath is not { Length: > 0 } exe) return;

        try
        {
            var list = (ICustomDestinationList)new DestinationList();
            list.BeginList(out _, typeof(IObjectArray).GUID, out _);

            var tasks = (IObjectCollection)new EnumerableObjectCollection();
            foreach (var workspace in workspaces)
                tasks.AddObject(Link(exe, workspace));

            list.AppendCategory(CategoryName, (IObjectArray)tasks);
            list.CommitList();
        }
        catch (COMException) { /* the jump list is cosmetic: never let it break the session */ }
    }

    private static IShellLinkW Link(string exe, Workspace workspace)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(exe);
        link.SetArguments($"{LaunchRequest.ContextSwitch} \"{workspace.Name}\"");
        link.SetIconLocation(exe, 0);
        link.SetDescription(Str.Format("Shell.JumpList.OpenFormat", workspace.Name));

        var properties = (IPropertyStore)link;
        var title = PropVariant.FromString(workspace.Name);
        try
        {
            var key = TitleKey;
            properties.SetValue(ref key, ref title);
            properties.Commit();
        }
        finally { PropVariantClear(ref title); }
        return link;
    }

    private static readonly PropertyKey TitleKey = new(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);

    // ── COM ───────────────────────────────────────────────────────────────

    [ComImport, Guid("77F10CF0-3DB5-4966-B520-B7C54FD35ED6"), ClassInterface(ClassInterfaceType.None)]
    private class DestinationList { }

    [ComImport, Guid("2D3468C1-36A7-43B6-AC24-D3F02FD9607A"), ClassInterface(ClassInterfaceType.None)]
    private class EnumerableObjectCollection { }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046"), ClassInterface(ClassInterfaceType.None)]
    private class ShellLink { }

    [ComImport, Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICustomDestinationList
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void BeginList(out uint maxSlots, [In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object removed);
        void AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string category, [MarshalAs(UnmanagedType.Interface)] IObjectArray items);
        void AppendKnownCategory(int category);
        void AddUserTasks([MarshalAs(UnmanagedType.Interface)] IObjectArray tasks);
        void CommitList();
        void GetRemovedDestinations([In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object removed);
        void DeleteList([MarshalAs(UnmanagedType.LPWStr)] string? appId);
        void AbortList();
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount(out uint count);
        void GetAt(uint index, [In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);
    }

    [ComImport, Guid("5632B1A4-E38A-400A-928A-D4CD63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectCollection
    {
        void GetCount(out uint count);
        void GetAt(uint index, [In] in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);
        void AddObject([MarshalAs(UnmanagedType.Interface)] object item);
        void AddFromArray([MarshalAs(UnmanagedType.Interface)] IObjectArray source);
        void RemoveObjectAt(uint index);
        void Clear();
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int max, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation(IntPtr path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId   = formatId;
        public readonly uint PropertyId = propertyId;
    }

    /// <summary>A <c>PROPVARIANT</c> holding a string (<c>VT_LPWSTR</c>), the only kind a link's title takes.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        private const ushort VT_LPWSTR = 31;

        [FieldOffset(0)] private ushort _type;
        [FieldOffset(8)] private IntPtr _value;

        public static PropVariant FromString(string value)
            => new() { _type = VT_LPWSTR, _value = Marshal.StringToCoTaskMemUni(value) };
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}
