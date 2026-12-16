using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// Just enough WASAPI for a spoken conversation and for music: shared-mode streams on the default endpoints, in the
/// communications category for capture — where Windows applies its echo cancellation, noise suppression and gain control —
/// with the playback endpoint set as the echo canceller's reference; for a song, an event-driven stream with a volume of its
/// own, and the notification that says when the default device changes. Formats are converted by the audio engine, so a
/// stream takes or gives float at the rate and channel count asked for, whatever the device's own.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WasapiStreams
{
    public const int RenderFlow  = 0;
    public const int CaptureFlow = 1;
    public const int ConsoleRole = 0;
    public const int MultimediaRole = 1;
    public const int CommunicationsRole = 2;

    /// <summary>AUDCLNT_E_DEVICE_INVALIDATED: the device a stream was opened on has gone, or been reconfigured.</summary>
    public const int DeviceInvalidated = unchecked((int)0x88890004);

    private const int ClsCtxAll = 0x17;
    private const uint AutoConvertPcm = 0x80000000, SrcDefaultQuality = 0x08000000, EventCallback = 0x00040000;
    private const ushort IeeeFloat = 3, Extensible = 0xFFFE;
    private const int CategoryCommunications = 3;

    private static readonly Guid AudioClient2Id     = new("726778CD-F60A-4eda-82DE-E47610CD78AA");
    private static readonly Guid CaptureClientId    = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    private static readonly Guid RenderClientId     = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    private static readonly Guid AudioClockId       = new("CD63314F-3FBA-4a1b-812C-EF96358728E7");
    private static readonly Guid EffectsManagerId   = new("4460B3AE-4B44-4527-8676-7548A8ACD260");
    private static readonly Guid EchoCancellationId = new("f4ae25b5-aaa3-437d-b6b3-dbbe2d0e9549");
    private static readonly Guid StreamVolumeId     = new("93014887-242D-4068-8A15-CF5E93B90FE3");
    private static readonly Guid IeeeFloatFormat    = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>The acoustic echo cancellation effect, as <c>IAudioEffectsManager</c> names it.</summary>
    private static readonly Guid EchoCancellationEffect = new("6f64adbe-8211-11e2-8c70-2c27d7f001fa");

    public static string DefaultEndpoint(int flow, int role)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        try
        {
            Check(enumerator.GetDefaultAudioEndpoint(flow, role, out var device));
            try
            {
                Check(device.GetId(out string id));
                return id;
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    /// <summary>
    /// An initialised shared-mode client on an endpoint, float at <paramref name="rate"/> in <paramref name="channels"/> — past two,
    /// in WAVE's speaker order — which Windows converts to the device's own format. An event-driven one signals the handle given to
    /// its <c>SetEventHandle</c> each time the device wants more.
    /// </summary>
    public static IAudioClient2 Open(string endpointId, bool communications, int rate, int bufferMs, int channels = 1, bool eventDriven = false)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDevice? device = null;
        try
        {
            Check(enumerator.GetDevice(endpointId, out device));
            var iid = AudioClient2Id;
            Check(device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object o));
            var client = (IAudioClient2)o;
            try
            {
                if (communications)
                {
                    var properties = new AudioClientProperties { Size = Marshal.SizeOf<AudioClientProperties>(), Category = CategoryCommunications };
                    Check(client.SetClientProperties(ref properties));
                }

                IntPtr format = DescribeFloat(rate, channels);
                try
                {
                    uint flags = AutoConvertPcm | SrcDefaultQuality | (eventDriven ? EventCallback : 0);
                    Check(client.Initialize(0, flags, bufferMs * 10_000L, 0, format, IntPtr.Zero));
                }
                finally { Marshal.FreeHGlobal(format); }
                return client;
            }
            catch
            {
                Marshal.ReleaseComObject(client);
                throw;
            }
        }
        finally
        {
            if (device is not null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    /// <summary>Float of <paramref name="channels"/> at <paramref name="rate"/> as the WAVEFORMATEX a stream is opened with — past two
    /// channels its extensible form, which names the speakers. The caller frees it.</summary>
    private static IntPtr DescribeFloat(int rate, int channels)
    {
        var format = new WaveFormatEx
        {
            FormatTag = IeeeFloat, Channels = (ushort)channels, SamplesPerSec = rate, BitsPerSample = 32,
            BlockAlign = (ushort)(4 * channels), AvgBytesPerSec = rate * 4 * channels,
        };
        if (channels <= 2)
        {
            IntPtr plain = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatEx>());
            Marshal.StructureToPtr(format, plain, false);
            return plain;
        }

        format.FormatTag = Extensible;
        format.Size = (ushort)(Marshal.SizeOf<WaveFormatExtensible>() - Marshal.SizeOf<WaveFormatEx>());
        var extensible = new WaveFormatExtensible { Format = format, ValidBitsPerSample = 32, ChannelMask = SpeakersFor(channels), SubFormat = IeeeFloatFormat };
        IntPtr pointer = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatExtensible>());
        Marshal.StructureToPtr(extensible, pointer, false);
        return pointer;
    }

    /// <summary>The speakers WAVE's channel order puts <paramref name="channels"/> on; none named past 7.1, and Windows takes them in order.</summary>
    private static uint SpeakersFor(int channels) => channels switch
    {
        3 => 0x7,     // front left, front right, centre
        4 => 0x33,    // front left, front right, back left, back right
        5 => 0x37,    // and the centre
        6 => 0x3F,    // 5.1
        7 => 0x13F,   // 6.1: and the back centre
        8 => 0x63F,   // 7.1: 5.1 and the sides
        _ => 0,
    };

    /// <summary>Whether Windows reports echo cancellation on for the stream.</summary>
    public static bool CancelsEcho(IAudioClient2 client)
    {
        var iid = EffectsManagerId;
        if (client.GetService(ref iid, out object o) != 0) return false;
        var manager = (IAudioEffectsManager)o;
        try
        {
            if (manager.GetAudioEffects(out IntPtr effects, out uint count) != 0) return false;
            try
            {
                int size = Marshal.SizeOf<AudioEffect>();
                for (int i = 0; i < count; i++)
                {
                    var effect = Marshal.PtrToStructure<AudioEffect>(effects + i * size);
                    if (effect.Id == EchoCancellationEffect && effect.State == 1) return true;
                }
                return false;
            }
            finally { if (effects != IntPtr.Zero) Marshal.FreeCoTaskMem(effects); }
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    /// <summary>Points the stream's echo canceller at a playback endpoint; false where the stream offers no control,
    /// and the canceller follows the default playback device.</summary>
    public static bool SetEchoReference(IAudioClient2 client, string renderEndpointId)
    {
        var iid = EchoCancellationId;
        if (client.GetService(ref iid, out object o) != 0) return false;
        try { return ((IAcousticEchoCancellationControl)o).SetEchoCancellationRenderEndpoint(renderEndpointId) == 0; }
        finally { Marshal.ReleaseComObject(o); }
    }

    public static IAudioCaptureClient Capture(IAudioClient2 client) => Service<IAudioCaptureClient>(client, CaptureClientId);
    public static IAudioRenderClient Render(IAudioClient2 client) => Service<IAudioRenderClient>(client, RenderClientId);
    public static IAudioClock Clock(IAudioClient2 client) => Service<IAudioClock>(client, AudioClockId);

    public static IAudioStreamVolume StreamVolume(IAudioClient2 client) => Service<IAudioStreamVolume>(client, StreamVolumeId);

    private static T Service<T>(IAudioClient2 client, Guid id) where T : class
    {
        Check(client.GetService(ref id, out object o));
        return (T)o;
    }

    /// <summary>
    /// A failed call as the portable code hears of it: a device that went away as <see cref="SoundDeviceLostException"/>, anything
    /// else WASAPI refuses — no device, a format it will not take — as <see cref="SoundDeviceException"/>, Windows' own error inside.
    /// </summary>
    public static void Check(int hr)
    {
        if (hr >= 0) return;
        var cause = Marshal.GetExceptionForHR(hr)!;
        if (hr == DeviceInvalidated) throw new SoundDeviceLostException(cause.Message, cause);
        throw new SoundDeviceException(cause.Message, cause);
    }

    /// <summary>Puts the calling thread in Windows' multimedia scheduling class for playback, so its wake-ups come on time under
    /// load; disposing takes it out. Where the scheduling service is not running the thread carries on as it was.</summary>
    public static PlaybackScheduling JoinPlaybackScheduling()
    {
        int task = 0;
        return new PlaybackScheduling(AvSetMmThreadCharacteristicsW("Playback", ref task));
    }

    /// <summary>A thread's place in the multimedia scheduling class, given up when disposed.</summary>
    public readonly struct PlaybackScheduling(IntPtr handle) : IDisposable
    {
        public void Dispose()
        {
            if (handle != IntPtr.Zero) AvRevertMmThreadCharacteristics(handle);
        }
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, ref int taskIndex);

    [DllImport("avrt.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport, Guid("726778CD-F60A-4eda-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient2
{
    [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint padding);
    [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    [PreserveSig] int GetMixFormat(out IntPtr format);
    [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(IntPtr handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    [PreserveSig] int IsOffloadCapable(int category, out int capable);
    [PreserveSig] int SetClientProperties(ref AudioClientProperties properties);
    [PreserveSig] int GetBufferSizeLimits(IntPtr format, int eventDriven, out long min, out long max);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
}

[ComImport, Guid("CD63314F-3FBA-4a1b-812C-EF96358728E7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClock
{
    [PreserveSig] int GetFrequency(out ulong frequency);
    [PreserveSig] int GetPosition(out ulong position, out ulong qpcPosition);
    [PreserveSig] int GetCharacteristics(out uint characteristics);
}

[ComImport, Guid("93014887-242D-4068-8A15-CF5E93B90FE3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioStreamVolume
{
    [PreserveSig] int GetChannelCount(out uint count);
    [PreserveSig] int SetChannelVolume(uint index, float level);
    [PreserveSig] int GetChannelVolume(uint index, out float level);
    [PreserveSig] int SetAllVolumes(uint count, [In, MarshalAs(UnmanagedType.LPArray)] float[] levels);
    [PreserveSig] int GetAllVolumes(uint count, [Out, MarshalAs(UnmanagedType.LPArray)] float[] levels);
}

[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, EndpointPropertyKey key);
}

/// <summary>PROPERTYKEY: which of an endpoint's properties changed.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct EndpointPropertyKey
{
    public Guid FormatId;
    public int PropertyId;
}

[ComImport, Guid("4460B3AE-4B44-4527-8676-7548A8ACD260"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEffectsManager
{
    [PreserveSig] int RegisterAudioEffectsChangedNotificationCallback(IntPtr client);
    [PreserveSig] int UnregisterAudioEffectsChangedNotificationCallback(IntPtr client);
    [PreserveSig] int GetAudioEffects(out IntPtr effects, out uint count);
    [PreserveSig] int SetAudioEffectState(Guid effectId, int state);
}

[ComImport, Guid("f4ae25b5-aaa3-437d-b6b3-dbbe2d0e9549"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAcousticEchoCancellationControl
{
    [PreserveSig] int SetEchoCancellationRenderEndpoint([MarshalAs(UnmanagedType.LPWStr)] string endpointId);
}

[StructLayout(LayoutKind.Sequential)]
internal struct AudioClientProperties
{
    public int Size;
    public int IsOffload;
    public int Category;
    public int Options;
}

[StructLayout(LayoutKind.Sequential)]
internal struct AudioEffect
{
    public Guid Id;
    public int CanSetState;
    public int State;
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormatEx
{
    public ushort FormatTag;
    public ushort Channels;
    public int SamplesPerSec;
    public int AvgBytesPerSec;
    public ushort BlockAlign;
    public ushort BitsPerSample;
    public ushort Size;
}

/// <summary>WAVEFORMATEXTENSIBLE: a format past two channels, with the speakers they go to.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 2)]
internal struct WaveFormatExtensible
{
    public WaveFormatEx Format;
    public ushort ValidBitsPerSample;
    public uint ChannelMask;
    public Guid SubFormat;
}
