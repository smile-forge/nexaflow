using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Microsoft.Win32.SafeHandles;

using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Colour;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// Windows' colour engine, Image Color Management (<c>mscms.dll</c>): profiles opened from memory, a transform from one to another, and
/// colours and samples put through it — and the profiles Windows installs in its colour folder.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MscmsColourEngine : IColourEngine
{
    public byte[]? Installed(SystemProfile profile) => InstalledBytes(profile switch
    {
        SystemProfile.Srgb => "sRGB Color Space Profile.icm",
        SystemProfile.PressCmyk => "RSWOP.icm",
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "no such system profile"),
    });

    public IColourTransform? Link(byte[] from, byte[] to, ColourIntent intent)
    {
        using var source = OpenProfile.Of(from);
        using var target = OpenProfile.Of(to);
        if (source.Handle == 0 || target.Handle == 0) return null;

        var handle = Native.CreateMultiProfileTransform(
            [source.Handle, target.Handle], 2, [Intent(intent)], 1, Native.BestMode, Native.AnyEngine);
        if (!handle.IsInvalid) return new Transform(handle);

        handle.Dispose();
        return null;
    }

    [LocalDiskOnly("colour profiles installed with Windows")]
    private static byte[]? InstalledBytes(string name)
    {
        try
        {
            var path = Path.Combine(Environment.SystemDirectory, "spool", "drivers", "color", name);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static uint Intent(ColourIntent intent) => intent switch
    {
        ColourIntent.Perceptual => Native.Perceptual,
        ColourIntent.Saturation => Native.Saturation,
        ColourIntent.AbsoluteColorimetric => Native.AbsoluteColorimetric,
        _ => Native.RelativeColorimetric,
    };

    /// <summary>
    /// One transform Windows made. Windows promises nothing about one transform used by two threads at once, and documents read in parallel
    /// share it, so a translation holds it alone.
    /// </summary>
    private sealed class Transform(TransformHandle handle) : IColourTransform
    {
        private readonly Lock _translating = new();

        public ColourWords Translate(ColourWords colour, ColourKind from, ColourKind to)
        {
            var input = new Native.Colour { First = colour.First, Second = colour.Second, Third = colour.Third, Fourth = colour.Fourth };
            Native.Colour output;
            lock (_translating) Check(Native.TranslateColors(handle, ref input, 1, Kind(from), out output, Kind(to)));
            return new ColourWords(output.First, output.Second, output.Third, output.Fourth);
        }

        public void Translate(ReadOnlySpan<byte> samples, SampleLayout from, int pixels, Span<byte> into, SampleLayout to)
        {
            lock (_translating)
            {
                Check(Native.TranslateBitmapBits(handle, ref MemoryMarshal.GetReference(samples), Layout(from), (uint)pixels, 1,
                    (uint)samples.Length, ref MemoryMarshal.GetReference(into), Layout(to), (uint)into.Length, 0, 0));
            }
        }

        public void Dispose() => handle.Dispose();
    }

    private static int Kind(ColourKind kind) => kind switch
    {
        ColourKind.Gray => Native.GrayColour,
        ColourKind.Rgb => Native.RgbColour,
        ColourKind.Lab => Native.LabColour,
        ColourKind.Cmyk => Native.CmykColour,
        _ => Native.XyzColour,
    };

    private static int Layout(SampleLayout layout) => layout switch
    {
        SampleLayout.Gray => Native.GraySamples,
        SampleLayout.Rgb => Native.RgbSamples,
        SampleLayout.Cmyk => Native.CmykSamples,
        SampleLayout.Lab => Native.LabSamples,
        SampleLayout.Lab16 => Native.Lab16Samples,
        _ => Native.XyzSamples,
    };

    private static void Check(bool translated)
    {
        if (!translated) throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    /// <summary>
    /// A profile Windows has open from its bytes, which stay where they are until it is closed; its handle is 0 where Windows cannot read
    /// them.
    /// </summary>
    private readonly struct OpenProfile : IDisposable
    {
        private readonly GCHandle _bytes;

        private OpenProfile(GCHandle bytes, nint handle)
        {
            _bytes = bytes;
            Handle = handle;
        }

        public nint Handle { get; }

        public static OpenProfile Of(byte[] profile)
        {
            var bytes = GCHandle.Alloc(profile, GCHandleType.Pinned);
            var location = new Native.ProfileLocation { Type = Native.ProfileInMemory, Data = bytes.AddrOfPinnedObject(), Size = (uint)profile.Length };
            return new OpenProfile(bytes, Native.OpenColorProfileW(ref location, Native.ReadAccess, Native.ShareRead, Native.OpenExisting));
        }

        public void Dispose()
        {
            if (Handle != 0) Native.CloseColorProfile(Handle);
            _bytes.Free();
        }
    }

    /// <summary>A colour transform Windows made, deleted when nothing holds it.</summary>
    private sealed class TransformHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public TransformHandle() : base(ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle() => Native.DeleteColorTransform(handle);
    }

    private static class Native
    {
        public const uint ProfileInMemory = 2;          // PROFILE_MEMBUFFER
        public const uint ReadAccess = 1;               // PROFILE_READ
        public const uint ShareRead = 1;                // FILE_SHARE_READ
        public const uint OpenExisting = 3;             // OPEN_EXISTING
        public const uint Perceptual = 0;               // INTENT_PERCEPTUAL
        public const uint RelativeColorimetric = 1;     // INTENT_RELATIVE_COLORIMETRIC
        public const uint Saturation = 2;               // INTENT_SATURATION
        public const uint AbsoluteColorimetric = 3;     // INTENT_ABSOLUTE_COLORIMETRIC
        public const uint BestMode = 3;                 // BEST_MODE
        public const uint AnyEngine = 0;                // INDEX_DONT_CARE

        // Bitmap formats, by the order their bytes lie in memory, which is not always the order the name says.
        public const int GraySamples = 0x209;           // BM_GRAY
        public const int RgbSamples = 0x04;             // BM_BGRTRIPLETS: red, green, blue
        public const int CmykSamples = 0x305;           // BM_KYMCQUADS: cyan, magenta, yellow, black
        public const int LabSamples = 0x203;            // BM_LabTRIPLETS: L*, a*, b*
        public const int XyzSamples = 0x201;            // BM_XYZTRIPLETS: X, Y, Z
        public const int Lab16Samples = 0x503;          // BM_16b_Lab: L*, a*, b*, sixteen bits each

        // Single colours, sixteen bits a component.
        public const int GrayColour = 1;                // COLOR_GRAY
        public const int RgbColour = 2;                 // COLOR_RGB
        public const int XyzColour = 3;                 // COLOR_XYZ
        public const int LabColour = 5;                 // COLOR_Lab
        public const int CmykColour = 7;                // COLOR_CMYK

        /// <summary><c>PROFILE</c>: where a profile is, here a buffer in memory.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct ProfileLocation
        {
            public uint Type;
            public nint Data;
            public uint Size;
        }

        /// <summary>
        /// <c>COLOR</c>: one colour, its components sixteen bits each in the order its colour type names them. The union is sixteen bytes on
        /// x64, as large as its widest member, a DWORD and a pointer.
        /// </summary>
        [StructLayout(LayoutKind.Explicit, Size = 16)]
        public struct Colour
        {
            [FieldOffset(0)] public ushort First;
            [FieldOffset(2)] public ushort Second;
            [FieldOffset(4)] public ushort Third;
            [FieldOffset(6)] public ushort Fourth;
        }

        [DllImport("mscms.dll", SetLastError = true, ExactSpelling = true)]
        public static extern nint OpenColorProfileW(ref ProfileLocation profile, uint access, uint share, uint creation);

        [DllImport("mscms.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseColorProfile(nint profile);

        [DllImport("mscms.dll", SetLastError = true, ExactSpelling = true)]
        public static extern TransformHandle CreateMultiProfileTransform(
            nint[] profiles, uint profileCount, uint[] intents, uint intentCount, uint flags, uint preferredEngine);

        [DllImport("mscms.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteColorTransform(nint transform);

        [DllImport("mscms.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TranslateBitmapBits(
            TransformHandle transform, ref byte input, int inputFormat, uint width, uint height, uint inputStride,
            ref byte output, int outputFormat, uint outputStride, nint callback, nint callbackData);

        [DllImport("mscms.dll", SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TranslateColors(
            TransformHandle transform, ref Colour input, uint count, int inputType, out Colour output, int outputType);
    }
}
