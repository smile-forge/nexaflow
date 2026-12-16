using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Nexaflow.Shell.Platform.Windows.Printing;

/// <summary>
/// The printers Windows' spooler knows — the machine's own and the connections the reader has made — by name, and which of them is the
/// reader's default. Asked of the spooler each time a print is asked for, so a printer added since is offered.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class InstalledPrinters
{
    /// <summary>Every printer the spooler offers, the default first, then by name.</summary>
    public static IReadOnlyList<string> All()
    {
        const uint Flags = Native.EnumLocal | Native.EnumConnections;

        Native.EnumPrinters(Flags, null, 4, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0) return [];

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!Native.EnumPrinters(Flags, null, 4, buffer, needed, out _, out var returned)) throw new Win32Exception();

            var names = new List<string>((int)returned);
            var size = Marshal.SizeOf<Native.PrinterInfo4>();
            for (var at = 0; at < returned; at++)
            {
                var info = Marshal.PtrToStructure<Native.PrinterInfo4>(buffer + (at * size));
                if (info.Name is { Length: > 0 } name) names.Add(name);
            }

            var preferred = Default();
            return [.. names.OrderBy(name => name == preferred ? 0 : 1).ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase)];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>The reader's default printer, or null where none is set.</summary>
    public static string? Default()
    {
        var length = 0;
        Native.GetDefaultPrinter(null, ref length);
        if (length <= 0) return null;

        var name = new StringBuilder(length);
        return Native.GetDefaultPrinter(name, ref length) ? name.ToString() : null;
    }

    /// <summary>
    /// The printer's own default settings, as the device mode its driver keeps — what a print ticket is merged over, so what the reader does
    /// not choose stays as the printer is set. Freed by the caller with <see cref="Marshal.FreeHGlobal"/>.
    /// </summary>
    public static (IntPtr Mode, int Size) DefaultMode(string printer)
    {
        if (!Native.OpenPrinter(printer, out var handle, IntPtr.Zero)) throw new Win32Exception();

        try
        {
            var size = Native.DocumentProperties(IntPtr.Zero, handle, printer, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) throw new Win32Exception();

            var mode = Marshal.AllocHGlobal(size);
            if (Native.DocumentProperties(IntPtr.Zero, handle, printer, mode, IntPtr.Zero, Native.OutBuffer) < 0)
            {
                Marshal.FreeHGlobal(mode);
                throw new Win32Exception();
            }

            return (mode, size);
        }
        finally
        {
            Native.ClosePrinter(handle);
        }
    }

    private static class Native
    {
        public const uint EnumLocal = 0x2, EnumConnections = 0x4;
        public const int OutBuffer = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PrinterInfo4
        {
            public string? Name;
            public string? Server;
            public uint Attributes;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr printers, uint size, out uint needed, out uint returned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool GetDefaultPrinter(StringBuilder? name, ref int length);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);

        [DllImport("winspool.drv", SetLastError = true)]
        public static extern bool ClosePrinter(IntPtr printer);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int DocumentProperties(IntPtr window, IntPtr printer, string name, IntPtr output, IntPtr input, int mode);
    }
}
