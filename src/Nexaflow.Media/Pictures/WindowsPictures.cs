using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Nexaflow.Media.Pictures;

/// <summary>What a picture's samples are, as its file holds them.</summary>
public enum PictureColours
{
    /// <summary>Shades of grey, of any depth.</summary>
    Grey,

    /// <summary>Eight-bit red, green and blue, and nothing else.</summary>
    Rgb,

    /// <summary>Anything else: transparency, a palette, CMYK, deeper samples.</summary>
    Other,
}

/// <summary>
/// What a picture file says of itself before its pixels are read: how large its first frame is, whether it is a JPEG, what its
/// samples are, and which way up it is meant to be seen.
/// </summary>
/// <param name="Orientation">Its EXIF orientation, 1 to 8 (<see cref="BgraPicture.Upright"/>); 1 where it states none.</param>
public sealed record PictureFacts(int Width, int Height, bool IsJpeg, PictureColours Colours, int Orientation);

/// <summary>A picture as eight-bit blue, green, red and alpha, the alpha not multiplied in: <see cref="Bgra"/> row by row, four bytes a pixel.</summary>
public sealed record BgraPicture(int Width, int Height, byte[] Bgra)
{
    /// <summary>
    /// The picture as it is meant to be seen, where its EXIF <paramref name="orientation"/> says it is stored turned or mirrored: 2 mirrored
    /// across, 3 turned half round, 4 mirrored top to bottom, 5 mirrored across and turned three quarters clockwise, 6 turned a quarter
    /// clockwise, 7 mirrored across and turned a quarter clockwise, 8 turned three quarters clockwise. Itself for 1, or anything else.
    /// </summary>
    public BgraPicture Upright(int orientation)
    {
        var (mirrored, quarters) = orientation switch
        {
            2 => (true, 0),
            3 => (false, 2),
            4 => (true, 2),
            5 => (true, 3),
            6 => (false, 1),
            7 => (true, 1),
            8 => (false, 3),
            _ => (false, 0),
        };

        var picture = mirrored ? Mirrored() : this;
        return quarters == 0 ? picture : picture.Turned(quarters);
    }

    /// <summary>Mirrored left to right.</summary>
    private BgraPicture Mirrored()
    {
        var to = new byte[Bgra.Length];
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
            Array.Copy(Bgra, ((y * Width) + x) * 4, to, ((y * Width) + (Width - 1 - x)) * 4, 4);
        return new BgraPicture(Width, Height, to);
    }

    /// <summary>Turned <paramref name="quarters"/> quarters clockwise, 1 to 3.</summary>
    private BgraPicture Turned(int quarters)
    {
        var (width, height) = quarters == 2 ? (Width, Height) : (Height, Width);
        var to = new byte[Bgra.Length];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var (fromX, fromY) = quarters switch
            {
                1 => (y, Height - 1 - x),
                2 => (Width - 1 - x, Height - 1 - y),
                _ => (Width - 1 - y, x),
            };
            Array.Copy(Bgra, ((fromY * Width) + fromX) * 4, to, ((y * width) + x) * 4, 4);
        }

        return new BgraPicture(width, height, to);
    }
}

/// <summary>
/// A picture's first frame decoded whole, for code that edits it: its pixels at the depth asked for, the colour profile its file
/// carries, and which way up it is meant to be seen.
/// </summary>
/// <param name="IsDeep">Whether <see cref="Pixels"/> are sixteen-bit red, green, blue and alpha, the alpha not multiplied in, eight bytes a
/// pixel in this machine's byte order; otherwise they are eight-bit blue, green, red and alpha, the alpha multiplied in.</param>
/// <param name="Profile">The ICC profile the file embeds; null where it embeds none.</param>
/// <param name="Orientation">Its EXIF orientation, 1 to 8 (<see cref="BgraPicture.Upright"/>); 1 where it states none.</param>
public sealed record WindowsFrame(int Width, int Height, bool IsDeep, byte[] Pixels, byte[]? Profile, int Orientation)
{
    /// <summary>The bytes one row of <see cref="Pixels"/> takes.</summary>
    public int RowBytes => Width * (IsDeep ? 8 : 4);
}

/// <summary>The containers <see cref="WindowsPictures.Encode"/> writes.</summary>
public enum WindowsContainer
{
    /// <summary>A Windows bitmap, 32 bits a pixel.</summary>
    Bmp,

    /// <summary>A GIF, its palette of up to 256 colours chosen from the picture.</summary>
    Gif,
}

/// <summary>
/// Picture files read by the Windows Imaging Component — PNG, JPEG, TIFF, GIF, BMP, WebP and whatever codecs the machine has — for code
/// with no UI stack that must know what a picture is as well as what it shows: a document holding a JPEG as it is, its samples grey or
/// colour, and a photograph turned the way its camera said — and, for an editor, a frame whole at its own depth with its colour profile,
/// and a picture written as a BMP or a GIF. The first frame of a picture of several is the one read.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsPictures
{
    private static readonly Guid FactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid JpegContainer = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly Guid Bgra32 = Format(0x0f);
    private static readonly Guid Bgr24 = Format(0x0c);
    private static readonly Guid Pbgra32 = Format(0x10);
    private static readonly Guid Rgba64 = Format(0x16);
    private static readonly Guid Grey16 = Format(0x0b);
    private static readonly Guid BmpContainer = new("0af1d87e-fcfe-4188-bdeb-a7906471cbe3");
    private static readonly Guid GifContainer = new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5");

    /// <summary>The palette formats: one bit, two, four and eight a pixel.</summary>
    private static readonly HashSet<Guid> Indexed = [Format(0x01), Format(0x02), Format(0x03), Format(0x04)];

    private const int EncoderNoCache = 2;
    private const int PaletteCustom = 0;
    private const int ProfileContext = 1;
    private const int StatNoName = 1;

    /// <summary>The grey formats: one bit, two, four, eight and sixteen a sample, and floating point.</summary>
    private static readonly HashSet<Guid> Greys = [Format(0x05), Format(0x06), Format(0x07), Format(0x08), Format(0x0b), Format(0x11)];

    /// <summary>Where an EXIF orientation is kept: in a JPEG's APP1 segment, and in a TIFF's first directory.</summary>
    private static readonly string[] OrientationQueries = ["/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"];

    private const int DecodeMetadataCacheOnDemand = 0;
    private const ushort UnsignedShort = 18;

    /// <summary>What <paramref name="encoded"/> says of itself; null where Windows reads no picture from it.</summary>
    public static PictureFacts? Facts(byte[] encoded) =>
        Read(encoded, (factory, decoder, frame) =>
        {
            if (frame.GetSize(out var width, out var height) < 0 || frame.GetPixelFormat(out var format) < 0) return null;
            var jpeg = decoder.GetContainerFormat(out var container) >= 0 && container == JpegContainer;
            var colours = Greys.Contains(format) ? PictureColours.Grey : format == Bgr24 ? PictureColours.Rgb : PictureColours.Other;
            return new PictureFacts((int)width, (int)height, jpeg, colours, Orientation(frame));
        });

    /// <summary>The pixels of <paramref name="encoded"/>, as it is stored; null where Windows reads no picture from it.</summary>
    public static BgraPicture? Pixels(byte[] encoded) =>
        Read(encoded, (factory, _, frame) =>
        {
            IWICFormatConverter? converter = null;
            try
            {
                if (factory.CreateFormatConverter(out converter) < 0
                    || converter.Initialize((IWICBitmapSource)frame, Bgra32, 0, null, 0.0, 0) < 0
                    || converter.GetSize(out var width, out var height) < 0
                    || width == 0 || height == 0)
                    return null;

                var stride = checked((int)width * 4);
                var pixels = new byte[checked(stride * (int)height)];
                return converter.CopyPixels(IntPtr.Zero, (uint)stride, (uint)pixels.Length, pixels) < 0
                    ? null
                    : new BgraPicture((int)width, (int)height, pixels);
            }
            finally
            {
                if (converter is not null) Marshal.ReleaseComObject(converter);
            }
        });

    /// <summary>
    /// The first frame of <paramref name="encoded"/> at the depth its file holds: sixteen bits a channel where its samples are deeper than
    /// eight, eight bits otherwise. Null where Windows reads no picture from it.
    /// </summary>
    public static WindowsFrame? Frame(byte[] encoded) => Decode(encoded, alwaysDeep: false);

    /// <summary>The first frame of <paramref name="encoded"/> as sixteen bits a channel, shallower samples widened exactly; null where Windows reads
    /// no picture from it.</summary>
    public static WindowsFrame? DeepFrame(byte[] encoded) => Decode(encoded, alwaysDeep: true);

    private static WindowsFrame? Decode(byte[] encoded, bool alwaysDeep) =>
        Read(encoded, (factory, _, frame) =>
        {
            if (frame.GetPixelFormat(out var stored) < 0) return null;
            bool deep = alwaysDeep || IsDeep(factory, stored);
            // Sixteen-bit grey is read as it is stored and spread here: Windows' conversion to colour rounds through floating point.
            bool grey16 = deep && stored == Grey16;
            IWICFormatConverter? converter = null;
            try
            {
                if (factory.CreateFormatConverter(out converter) < 0
                    || converter.Initialize((IWICBitmapSource)frame, grey16 ? Grey16 : deep ? Rgba64 : Pbgra32, 0, null, 0.0, 0) < 0
                    || converter.GetSize(out var width, out var height) < 0
                    || width == 0 || height == 0)
                    return null;

                var stride = checked((int)width * (grey16 ? 2 : deep ? 8 : 4));
                var pixels = new byte[checked(stride * (int)height)];
                if (converter.CopyPixels(IntPtr.Zero, (uint)stride, (uint)pixels.Length, pixels) < 0) return null;
                if (grey16) pixels = SpreadGrey(pixels);
                return new WindowsFrame((int)width, (int)height, deep, pixels, Profile(factory, frame), Orientation(frame));
            }
            finally
            {
                if (converter is not null) Marshal.ReleaseComObject(converter);
            }
        });

    /// <summary>
    /// <paramref name="picture"/> written as <paramref name="container"/> — pixels alone, as neither has a place for anything else; a GIF's
    /// palette chosen from the picture by Windows, as its own encoder would.
    /// </summary>
    /// <exception cref="InvalidOperationException">Windows could not write it.</exception>
    public static byte[] Encode(BgraPicture picture, WindowsContainer container)
    {
        ArgumentNullException.ThrowIfNull(picture);
        IWICImagingFactory? factory = null;
        IStream? stream = null;
        IWICBitmapEncoder? encoder = null;
        IWICBitmapFrameEncode? frame = null;
        IWICBitmapSource? bitmap = null;
        IWICPalette? palette = null;
        IWICFormatConverter? converter = null;
        try
        {
            factory = (IWICImagingFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(FactoryClass, throwOnError: true)!)!;
            Check(CreateStreamOnHGlobal(IntPtr.Zero, true, out stream));
            Check(factory.CreateEncoder(container == WindowsContainer.Gif ? GifContainer : BmpContainer, IntPtr.Zero, out encoder));
            Check(encoder.Initialize(stream, EncoderNoCache));
            Check(encoder.CreateNewFrame(out frame, IntPtr.Zero));
            Check(frame.Initialize(IntPtr.Zero));
            Check(frame.SetSize((uint)picture.Width, (uint)picture.Height));

            var format = Bgra32;
            Check(frame.SetPixelFormat(ref format));
            Check(factory.CreateBitmapFromMemory((uint)picture.Width, (uint)picture.Height, Bgra32, (uint)(picture.Width * 4),
                                                 (uint)picture.Bgra.Length, picture.Bgra, out bitmap));
            var source = bitmap;
            if (format != Bgra32)
            {
                // The container takes another format — a GIF its palette's — so the picture is converted to it, through a palette chosen
                // from the picture where the format is one.
                if (Indexed.Contains(format))
                {
                    Check(factory.CreatePalette(out palette));
                    Check(palette.InitializeFromBitmap(bitmap, 256, false));
                    Check(frame.SetPalette(palette));
                }
                Check(factory.CreateFormatConverter(out converter));
                Check(converter.Initialize(bitmap, format, 0, palette, 0.0, palette is null ? 0 : PaletteCustom));
                source = (IWICBitmapSource)converter;
            }
            Check(frame.WriteSource(source, IntPtr.Zero));
            Check(frame.Commit());
            Check(encoder.Commit());
            return Written(stream);
        }
        catch (COMException ex)
        {
            throw new InvalidOperationException($"Windows could not write the picture as {container}: {ex.Message}", ex);
        }
        finally
        {
            foreach (var com in new object?[] { converter, palette, bitmap, frame, encoder, stream, factory })
                if (com is not null) Marshal.ReleaseComObject(com);
        }
    }

    /// <summary>Whether a pixel format holds more than eight bits a channel.</summary>
    private static bool IsDeep(IWICImagingFactory factory, Guid format)
    {
        if (factory.CreateComponentInfo(format, out var info) < 0 || info is not IWICPixelFormatInfo pixels) return false;
        try
        {
            return pixels.GetBitsPerPixel(out var bits) >= 0 && pixels.GetChannelCount(out var channels) >= 0 && channels > 0 && bits / channels > 8;
        }
        finally
        {
            Marshal.ReleaseComObject(info);
        }
    }

    /// <summary>Sixteen-bit greys as sixteen-bit red, green, blue and an opaque alpha, every value kept.</summary>
    private static byte[] SpreadGrey(byte[] greys)
    {
        var rgba = new byte[greys.Length * 4];
        for (int g = 0, o = 0; g < greys.Length; g += 2, o += 8)
        {
            rgba[o] = rgba[o + 2] = rgba[o + 4] = greys[g];
            rgba[o + 1] = rgba[o + 3] = rgba[o + 5] = greys[g + 1];
            rgba[o + 6] = rgba[o + 7] = 0xFF;
        }
        return rgba;
    }

    /// <summary>The ICC profile <paramref name="frame"/> embeds; null where it embeds none, or names a colour space rather than a profile.</summary>
    private static byte[]? Profile(IWICImagingFactory factory, IWICBitmapFrameDecode frame)
    {
        if (frame.GetColorContexts(0, null, out var count) < 0 || count == 0) return null;
        var contexts = new IWICColorContext[count];
        try
        {
            for (int i = 0; i < count; i++)
                if (factory.CreateColorContext(out contexts[i]) < 0) return null;
            if (frame.GetColorContexts(count, contexts, out _) < 0) return null;
            var first = contexts[0];
            if (first.GetContextType(out var kind) < 0 || kind != ProfileContext) return null;
            if (first.GetProfileBytes(0, null, out var size) < 0 || size == 0) return null;
            var profile = new byte[size];
            return first.GetProfileBytes(size, profile, out _) < 0 ? null : profile;
        }
        finally
        {
            foreach (var context in contexts)
                if (context is not null) Marshal.ReleaseComObject(context);
        }
    }

    /// <summary>Everything <paramref name="stream"/> holds, from its start.</summary>
    private static byte[] Written(IStream stream)
    {
        stream.Stat(out var stat, StatNoName);
        var bytes = new byte[checked((int)stat.cbSize)];
        stream.Seek(0, 0, IntPtr.Zero);
        stream.Read(bytes, bytes.Length, IntPtr.Zero);
        return bytes;
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    /// <summary>The first frame of <paramref name="encoded"/> handed to <paramref name="read"/>; null where Windows reads no picture from it.</summary>
    private static T? Read<T>(byte[] encoded, Func<IWICImagingFactory, IWICBitmapDecoder, IWICBitmapFrameDecode, T?> read) where T : class
    {
        ArgumentNullException.ThrowIfNull(encoded);
        if (encoded.Length == 0) return null;

        IWICImagingFactory? factory = null;
        IStream? stream = null;
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        try
        {
            factory = (IWICImagingFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(FactoryClass, throwOnError: true)!)!;
            stream = SHCreateMemStream(encoded, (uint)encoded.Length);
            if (stream is null) return null;
            if (factory.CreateDecoderFromStream(stream, IntPtr.Zero, DecodeMetadataCacheOnDemand, out decoder) < 0 || decoder is null) return null;
            if (decoder.GetFrame(0, out frame) < 0 || frame is null) return null;
            return read(factory, decoder, frame);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            foreach (var com in new object?[] { frame, decoder, stream, factory })
                if (com is not null) Marshal.ReleaseComObject(com);
        }
    }

    /// <summary>The frame's EXIF orientation, 1 to 8; 1 where it states none, or its metadata cannot be read.</summary>
    private static int Orientation(IWICBitmapFrameDecode frame)
    {
        if (frame.GetMetadataQueryReader(out var reader) < 0 || reader is null) return 1;
        var value = Marshal.AllocCoTaskMem(PropVariantSize);
        try
        {
            foreach (var query in OrientationQueries)
            {
                ClearBuffer(value);
                if (reader.GetMetadataByName(query, value) < 0) continue;
                try
                {
                    if ((ushort)Marshal.ReadInt16(value) == UnsignedShort && (ushort)Marshal.ReadInt16(value, 8) is var turned and >= 1 and <= 8)
                        return turned;
                }
                finally
                {
                    PropVariantClear(value);
                }
            }

            return 1;
        }
        finally
        {
            Marshal.FreeCoTaskMem(value);
            Marshal.ReleaseComObject(reader);
        }
    }

    /// <summary>How large a PROPVARIANT is on this process's architecture.</summary>
    private static int PropVariantSize => IntPtr.Size == 8 ? 24 : 16;

    private static void ClearBuffer(IntPtr at)
    {
        for (var i = 0; i < PropVariantSize; i++) Marshal.WriteByte(at, i, 0);
    }

    /// <summary>WIC's pixel format <c>6fddc324-4e03-4bfe-b185-3d77768dc9</c><paramref name="last"/>.</summary>
    private static Guid Format(byte last) => new(0x6fddc324, 0x4e03, 0x4bfe, 0xb1, 0x85, 0x3d, 0x77, 0x76, 0x8d, 0xc9, last);

    [DllImport("shlwapi.dll", ExactSpelling = true)]
    private static extern IStream? SHCreateMemStream(byte[] data, uint size);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(IntPtr value);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CreateStreamOnHGlobal(IntPtr memory, [MarshalAs(UnmanagedType.Bool)] bool deleteOnRelease, out IStream stream);

    [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICImagingFactory
    {
        void _VtblGap1_1();   // CreateDecoderFromFilename
        [PreserveSig] int CreateDecoderFromStream(IStream stream, IntPtr vendor, int options, out IWICBitmapDecoder decoder);
        void _VtblGap2_1();   // CreateDecoderFromFileHandle
        [PreserveSig] int CreateComponentInfo(in Guid component, [MarshalAs(UnmanagedType.IUnknown)] out object info);
        void _VtblGap3_1();   // CreateDecoder
        [PreserveSig] int CreateEncoder(in Guid container, IntPtr vendor, out IWICBitmapEncoder encoder);
        [PreserveSig] int CreatePalette(out IWICPalette palette);
        [PreserveSig] int CreateFormatConverter(out IWICFormatConverter converter);
        void _VtblGap4_4();   // CreateBitmapScaler, CreateBitmapClipper, CreateBitmapFlipRotator, CreateStream
        [PreserveSig] int CreateColorContext(out IWICColorContext context);
        void _VtblGap5_4();   // CreateColorTransformer, CreateBitmap, CreateBitmapFromSource, CreateBitmapFromSourceRect
        [PreserveSig] int CreateBitmapFromMemory(uint width, uint height, in Guid format, uint stride, uint size,
                                                 [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 4)] byte[] pixels, out IWICBitmapSource bitmap);
    }

    [ComImport, Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapSource
    {
    }

    [ComImport, Guid("e8eda601-3d48-431a-ab44-69059be88bbe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICPixelFormatInfo
    {
        void _VtblGap1_10();  // IWICComponentInfo's eight, GetFormatGUID, GetColorContext
        [PreserveSig] int GetBitsPerPixel(out uint bits);
        [PreserveSig] int GetChannelCount(out uint channels);
    }

    [ComImport, Guid("3c613a02-34b2-44ea-9a7c-45aea9c6fd6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICColorContext
    {
        void _VtblGap1_3();   // InitializeFromFilename, InitializeFromMemory, InitializeFromExifColorSpace
        [PreserveSig] int GetContextType(out int kind);
        [PreserveSig] int GetProfileBytes(uint size, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] byte[]? profile, out uint actual);
    }

    [ComImport, Guid("00000040-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICPalette
    {
        void _VtblGap1_2();   // InitializePredefined, InitializeCustom
        [PreserveSig] int InitializeFromBitmap(IWICBitmapSource source, uint count, [MarshalAs(UnmanagedType.Bool)] bool addTransparent);
    }

    [ComImport, Guid("00000103-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapEncoder
    {
        [PreserveSig] int Initialize(IStream stream, int cacheOption);
        void _VtblGap1_6();   // GetContainerFormat, GetEncoderInfo, SetColorContexts, SetPalette, SetThumbnail, SetPreview
        [PreserveSig] int CreateNewFrame(out IWICBitmapFrameEncode frame, IntPtr options);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("00000105-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapFrameEncode
    {
        [PreserveSig] int Initialize(IntPtr options);
        [PreserveSig] int SetSize(uint width, uint height);
        void _VtblGap1_1();   // SetResolution
        [PreserveSig] int SetPixelFormat(ref Guid format);
        void _VtblGap2_1();   // SetColorContexts
        [PreserveSig] int SetPalette(IWICPalette palette);
        void _VtblGap3_2();   // SetThumbnail, WritePixels
        [PreserveSig] int WriteSource(IWICBitmapSource source, IntPtr rectangle);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapDecoder
    {
        void _VtblGap1_2();   // QueryCapability, Initialize
        [PreserveSig] int GetContainerFormat(out Guid format);
        void _VtblGap2_7();   // GetDecoderInfo … GetFrameCount
        [PreserveSig] int GetFrame(uint index, out IWICBitmapFrameDecode frame);
    }

    [ComImport, Guid("3b16811b-6a43-4ec9-a813-3d930c13b940"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapFrameDecode
    {
        [PreserveSig] int GetSize(out uint width, out uint height);
        [PreserveSig] int GetPixelFormat(out Guid format);
        void _VtblGap1_3();   // GetResolution, CopyPalette, CopyPixels
        [PreserveSig] int GetMetadataQueryReader(out IWICMetadataQueryReader reader);
        [PreserveSig] int GetColorContexts(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IWICColorContext[]? contexts, out uint actual);
    }

    [ComImport, Guid("30989668-e1c9-4597-b395-458eedb808df"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICMetadataQueryReader
    {
        void _VtblGap1_2();   // GetContainerFormat, GetLocation
        [PreserveSig] int GetMetadataByName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr value);
    }

    [ComImport, Guid("00000301-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICFormatConverter
    {
        [PreserveSig] int GetSize(out uint width, out uint height);
        void _VtblGap1_3();   // GetPixelFormat, GetResolution, CopyPalette
        [PreserveSig] int CopyPixels(IntPtr rectangle, uint stride, uint bufferSize, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] buffer);
        [PreserveSig] int Initialize(IWICBitmapSource source, in Guid format, int dither, IWICPalette? palette, double alphaThreshold, int paletteType);
    }
}
