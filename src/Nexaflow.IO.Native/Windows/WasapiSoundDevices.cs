using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// Windows' sound devices through WASAPI (<see cref="WasapiStreams"/>): shared-mode streams on the default endpoints — the multimedia
/// one for music, the console one for a voice — and the communications microphone, in the communications category where Windows
/// applies its echo cancellation, noise suppression and gain control.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WasapiSoundDevices : ISoundDevices
{
    public ISoundOutput OpenOutput(SoundRole role, int sampleRate, int channels, TimeSpan buffer, EventWaitHandle? ready = null)
    {
        var endpoint = WasapiStreams.DefaultEndpoint(WasapiStreams.RenderFlow, RoleOf(role));
        var client = WasapiStreams.Open(endpoint, communications: false, sampleRate, (int)buffer.TotalMilliseconds, channels, eventDriven: ready is not null);
        try
        {
            if (ready is not null) WasapiStreams.Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            return new Output(endpoint, client, sampleRate, channels);
        }
        catch
        {
            Marshal.ReleaseComObject(client);
            throw;
        }
    }

    public ISoundCapture OpenVoiceCapture(int sampleRate, TimeSpan buffer, string echoReference)
    {
        var microphone = WasapiStreams.DefaultEndpoint(WasapiStreams.CaptureFlow, WasapiStreams.CommunicationsRole);
        var client = WasapiStreams.Open(microphone, communications: true, sampleRate, (int)buffer.TotalMilliseconds);
        try
        {
            WasapiStreams.SetEchoReference(client, echoReference);
            return new Capture(client, WasapiStreams.CancelsEcho(client));
        }
        catch
        {
            Marshal.ReleaseComObject(client);
            throw;
        }
    }

    public IDisposable WatchDefaultOutput(SoundRole role, Action changed) => new DefaultDeviceWatch(RoleOf(role), changed);

    public IDisposable SchedulePlayback() => WasapiStreams.JoinPlaybackScheduling();

    private static int RoleOf(SoundRole role) => role == SoundRole.Voice ? WasapiStreams.ConsoleRole : WasapiStreams.MultimediaRole;

    /// <summary>A render client with its buffer, clock and volume.</summary>
    private sealed class Output : ISoundOutput
    {
        private readonly IAudioClient2 _client;
        private readonly IAudioRenderClient _render;
        private readonly IAudioClock _clock;
        private readonly IAudioStreamVolume _volume;
        private readonly float[] _levels;
        private readonly ulong _frequency;
        private readonly int _rate, _channels;
        private bool _disposed;

        public Output(string endpointId, IAudioClient2 client, int rate, int channels)
        {
            EndpointId = endpointId;
            _client = client;
            _rate = rate;
            _channels = channels;
            WasapiStreams.Check(client.GetBufferSize(out uint frames));
            BufferFrames = (int)frames;
            _render = WasapiStreams.Render(client);
            _clock = WasapiStreams.Clock(client);
            _volume = WasapiStreams.StreamVolume(client);
            WasapiStreams.Check(_clock.GetFrequency(out _frequency));
            // The stream's volume has a level per channel of what Windows converts the sound to — the device's channels, which a
            // mono sound on stereo speakers is not; what is written has the stream's own.
            WasapiStreams.Check(_volume.GetChannelCount(out uint levels));
            _levels = new float[levels];
        }

        public string EndpointId { get; }

        public int BufferFrames { get; }

        public int Room
        {
            get
            {
                WasapiStreams.Check(_client.GetCurrentPadding(out uint padding));
                return BufferFrames - (int)padding;
            }
        }

        public long PlayedFrames
        {
            get
            {
                WasapiStreams.Check(_clock.GetPosition(out ulong position, out _));
                return (long)(position * (ulong)_rate / _frequency);
            }
        }

        public unsafe Span<float> BeginWrite(int frames)
        {
            WasapiStreams.Check(_render.GetBuffer((uint)frames, out IntPtr data));
            return new Span<float>((void*)data, frames * _channels);
        }

        public void EndWrite(int frames) => WasapiStreams.Check(_render.ReleaseBuffer((uint)frames, 0));

        public void Start() => WasapiStreams.Check(_client.Start());

        public void Stop() => WasapiStreams.Check(_client.Stop());

        public void Reset()
        {
            Stop();
            WasapiStreams.Check(_client.Reset());
        }

        public void SetVolume(float level)
        {
            Array.Fill(_levels, level);
            WasapiStreams.Check(_volume.SetAllVolumes((uint)_levels.Length, _levels));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _client.Stop();   // the device may already be gone: nothing to stop, and nothing to say
            Marshal.ReleaseComObject(_volume);
            Marshal.ReleaseComObject(_clock);
            Marshal.ReleaseComObject(_render);
            Marshal.ReleaseComObject(_client);
        }
    }

    /// <summary>A capture client, packet by packet.</summary>
    private sealed class Capture(IAudioClient2 client, bool cancelsEcho) : ISoundCapture
    {
        private readonly IAudioCaptureClient _capture = WasapiStreams.Capture(client);
        private bool _disposed;

        public bool CancelsEcho { get; } = cancelsEcho;

        public void Start() => WasapiStreams.Check(client.Start());

        public void Stop() => WasapiStreams.Check(client.Stop());

        public int NextPacketFrames() => _capture.GetNextPacketSize(out uint frames) == 0 ? (int)frames : 0;

        public void ReadPacket(Span<float> into)
        {
            WasapiStreams.Check(_capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _));
            try
            {
                var packet = into[..(int)frames];
                if ((flags & 1) != 0) packet.Clear();   // AUDCLNT_BUFFERFLAGS_SILENT
                else unsafe { new ReadOnlySpan<float>((void*)data, packet.Length).CopyTo(packet); }
            }
            finally { WasapiStreams.Check(_capture.ReleaseBuffer(frames)); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Marshal.ReleaseComObject(_capture);
            Marshal.ReleaseComObject(client);
        }
    }
}

/// <summary>
/// Says when Windows makes another device the default for a role — chosen by the listener, or because the one in use went away —
/// through an endpoint notification registered with the device enumerator. The callback comes on a thread of Windows' own.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DefaultDeviceWatch : IMMNotificationClient, IDisposable
{
    private readonly IMMDeviceEnumerator _enumerator;
    private readonly int _role;
    private readonly Action _changed;

    public DefaultDeviceWatch(int role, Action changed)
    {
        _role = role;
        _changed = changed;
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        try { WasapiStreams.Check(_enumerator.RegisterEndpointNotificationCallback(this)); }
        catch
        {
            Marshal.ReleaseComObject(_enumerator);
            throw;
        }
    }

    public void Dispose()
    {
        _enumerator.UnregisterEndpointNotificationCallback(this);
        Marshal.ReleaseComObject(_enumerator);
    }

    int IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId)
    {
        if (flow == WasapiStreams.RenderFlow && role == _role) _changed();
        return 0;
    }

    int IMMNotificationClient.OnDeviceStateChanged(string deviceId, int newState) => 0;

    int IMMNotificationClient.OnDeviceAdded(string deviceId) => 0;

    int IMMNotificationClient.OnDeviceRemoved(string deviceId) => 0;

    int IMMNotificationClient.OnPropertyValueChanged(string deviceId, EndpointPropertyKey key) => 0;
}
