using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nexaflow.Media.Audio;

/// <summary>
/// A sound played to the speakers: the default multimedia device, followed when Windows makes another the default or the one in use
/// goes away. It plays through a shared WASAPI stream at the sound's own rate and channel count, which Windows brings to the device's.
/// <para>
/// Decoding runs ahead on a thread of its own (<see cref="SoundFeed"/>); a second thread, woken by the device every period, moves
/// what is decoded into the device's buffer. The two meet only at the feed's counters, so neither takes a lock, and nothing is
/// allocated while it plays. Play, pause, seek and volume may be asked from any thread and are taken up at once: a seek drops what
/// the device still held, so it is heard straight away, and the volume is the stream's own, so it changes what is already queued.
/// </para>
/// <para>
/// A tapped playback keeps what it decodes folded to one channel, so <see cref="CopyHeard"/> can hand a visualiser the stretch
/// that has just been heard — by the device's clock, not what was last decoded, which runs ahead of it. Made paused. Owns the sound.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SoundPlayback : IDisposable
{
    /// <summary>How long the device's buffer is: what a pause leaves queued and a seek drops.</summary>
    private const int BufferMs = 100;

    /// <summary>How far ahead of the device the sound is decoded.</summary>
    private const double AheadSeconds = 0.5;

    /// <summary>How far behind what was decoded the tap still holds: the device's buffer and a visualiser's window, with room to spare.</summary>
    private const double TapSeconds = 0.5;

    /// <summary>How often a playing stream is looked at when the device's own wake-up does not come.</summary>
    private const int PlayingWakeMs = 20;

    private readonly SoundFeed _feed;
    private readonly Thread _thread;
    private readonly AutoResetEvent _deviceReady = new(false), _wake = new(false);
    private readonly WaitHandle[] _waits;
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile bool _playing, _ended, _disposed, _volumeChanged = true, _deviceChanged;
    private volatile float _volume = 1f;

    /// <summary>The sound's frame the listener has heard to, and the ring frame it is at.</summary>
    private long _heardFrame, _heardRing;

    /// <summary>Held while a seek is asked for and while the listener's place is said, so that neither speaks over the other.</summary>
    private readonly Lock _heardGate = new();

    /// <exception cref="COMException">There are no speakers to play to.</exception>
    public SoundPlayback(ISoundSource sound, bool loop = false, bool tapped = false)
    {
        try { _feed = new SoundFeed(sound, loop, AheadSeconds, tapped, TapSeconds); }
        catch
        {
            sound.Dispose();
            throw;
        }
        Length = sound.Length;
        _heardFrame = sound.Position;
        _waits = [_deviceReady, _wake];
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "sound playback" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        try { _opened.Task.GetAwaiter().GetResult(); }
        catch
        {
            _thread.Join();
            throw;
        }
    }

    /// <summary>How long the sound lasts.</summary>
    public TimeSpan Length { get; }

    /// <summary>Playing, or asked to: false once paused, and once the sound has ended.</summary>
    public bool IsPlaying => _playing;

    /// <summary>Where the listener is in the sound.</summary>
    public TimeSpan Position => TimeSpan.FromSeconds((double)Volatile.Read(ref _heardFrame) / _feed.SampleRate);

    /// <summary>0 (silent) to 1 (as decoded).</summary>
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            _volumeChanged = true;
            Wake();
        }
    }

    /// <summary>The sound played to its end. Raised on the playback thread.</summary>
    public event Action? Ended;

    /// <summary>Playback stopped: the sound could not be decoded further, or there are no speakers left to play to. Raised on the
    /// playback thread.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Plays from where it is — from the beginning again once it has ended.</summary>
    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ended) Seek(TimeSpan.Zero);
        _playing = true;
        Wake();
    }

    public void Pause()
    {
        _playing = false;
        Wake();
    }

    /// <summary>Moves to <paramref name="position"/>, kept within the sound — playing on from there if it was playing.</summary>
    public void Seek(TimeSpan position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        long frame = (long)Math.Round(Math.Max(0, position.TotalSeconds) * _feed.SampleRate);
        if (_feed.Frames > 0) frame = Math.Min(frame, _feed.Frames);
        _ended = false;
        lock (_heardGate)
        {
            _feed.RequestSeek(frame);
            Volatile.Write(ref _heardFrame, frame);
        }
        Wake();
    }

    /// <summary>
    /// Copies the last <paramref name="mono"/>.Length frames heard, folded to one channel, oldest first; false for a playback made
    /// without a tap, or when they are not held — before anything is heard, or after a seek until the device catches up.
    /// </summary>
    public bool CopyHeard(Span<float> mono) => _feed.CopyTapped(Volatile.Read(ref _heardRing), mono);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Wake();
        if (Thread.CurrentThread != _thread) _thread.Join();
    }

    private void Wake()
    {
        try { _wake.Set(); }
        catch (ObjectDisposedException) { }   // asked after the playback thread let go: nothing is left to wake
    }

    // ── The playback thread ───────────────────────────────────────────────────

    private void Run()
    {
        using var scheduling = WasapiStreams.JoinPlaybackScheduling();
        DefaultDeviceWatch? watch = null;
        Device? device = null;
        try
        {
            watch = new DefaultDeviceWatch(() => { _deviceChanged = true; Wake(); });
            device = Device.Open(_feed.SampleRate, _feed.Channels, _deviceReady);
            _opened.TrySetResult();
        }
        catch (Exception failure)
        {
            watch?.Dispose();
            Release(null);
            _opened.TrySetException(failure);
            return;
        }

        try
        {
            while (!_disposed)
            {
                WaitHandle.WaitAny(_waits, _playing ? PlayingWakeMs : Timeout.Infinite);
                if (_disposed) break;
                try
                {
                    if (_deviceChanged || device is null)
                    {
                        var gone = device;
                        device = null;   // let go before opening, so a failed open leaves nothing disposed behind
                        device = Reopen(gone);
                    }
                    if (device is not null) Serve(device);
                }
                catch (COMException e) when (e.HResult == WasapiStreams.DeviceInvalidated)
                {
                    _deviceChanged = true;   // the device went away mid-call: open the new default on the next pass
                    Wake();
                }
                catch (Exception failure)
                {
                    // Anything else the device refuses stops playback and says why; the thread lives on, and the next Play
                    // opens the device afresh.
                    _playing = false;
                    _deviceChanged = true;
                    Failed?.Invoke(failure);
                }
            }
        }
        finally
        {
            watch.Dispose();
            Release(device);
        }
    }

    /// <summary>One pass: the volume, a seek, then as much of the sound as the device has room for, where the listener is, and the end.</summary>
    private void Serve(Device device)
    {
        if (_volumeChanged)
        {
            _volumeChanged = false;
            device.SetVolume(_volume);
        }

        if (_feed.TryJump(out var mark))
        {
            device.Drop();
            device.RingAtStart = mark.Start;
        }
        if (_feed.SeekPending) return;   // what the ring holds is for the old position: feed nothing until the decoder has moved

        if (!_playing)
        {
            device.Stop();
            Heard(device);
            return;
        }

        int room = device.Room;
        if (room > 0) device.Write(_feed, room);
        device.Start();
        Heard(device);

        if (_feed.Ended && device.Room == device.BufferFrames)
        {
            device.Stop();
            _playing = false;
            _ended = true;
            PublishHeard(_feed.Taken);
            if (_feed.Failure is { } failure) Failed?.Invoke(failure);
            else Ended?.Invoke();
        }
    }

    /// <summary>Publishes where the listener is, by the device's clock.</summary>
    private void Heard(Device device)
    {
        long ring = Math.Min(device.RingAtStart + device.PlayedFrames, _feed.Taken);
        Volatile.Write(ref _heardRing, ring);
        PublishHeard(ring);
    }

    /// <summary>Says where the listener is, from what was taken up to ring frame <paramref name="ring"/> — unless a seek has been asked
    /// for that the ring has not caught up with, for then <see cref="Seek"/> has said it.</summary>
    private void PublishHeard(long ring)
    {
        // Under the gate no seek arrives between asking the feed and reading its mark, which would map an old ring frame to the new place.
        lock (_heardGate)
        {
            if (_feed.CaughtUp) Volatile.Write(ref _heardFrame, _feed.SourceFrameAt(ring));
        }
    }

    /// <summary>
    /// The device let go and the default one opened in its place, the sound carried on from where the listener was — or, with no
    /// speakers left, none, playback stopped and the reason raised; the next <see cref="Play"/> looks again.
    /// </summary>
    private Device? Reopen(Device? device)
    {
        _deviceChanged = false;
        device?.Dispose();
        try
        {
            var opened = Device.Open(_feed.SampleRate, _feed.Channels, _deviceReady);
            _volumeChanged = true;
            _feed.RequestSeek(Volatile.Read(ref _heardFrame));
            return opened;
        }
        catch (COMException failure)
        {
            if (_playing)
            {
                _playing = false;
                Failed?.Invoke(failure);
            }
            return null;
        }
    }

    private void Release(Device? device)
    {
        device?.Dispose();
        _feed.Dispose();
        _deviceReady.Dispose();
        _wake.Dispose();
    }

    /// <summary>The shared stream on one device: its buffer, clock and volume, and whether it is running.</summary>
    private sealed class Device : IDisposable
    {
        private readonly IAudioClient2 _client;
        private readonly IAudioRenderClient _render;
        private readonly IAudioClock _clock;
        private readonly IAudioStreamVolume _volume;
        private readonly float[] _levels;
        private readonly ulong _frequency;
        private readonly int _rate;
        private bool _running;

        private Device(IAudioClient2 client, int rate, int channels)
        {
            _client = client;
            _rate = rate;
            WasapiStreams.Check(client.GetBufferSize(out uint frames));
            BufferFrames = (int)frames;
            _render = WasapiStreams.Render(client);
            _clock = WasapiStreams.Clock(client);
            _volume = WasapiStreams.StreamVolume(client);
            WasapiStreams.Check(_clock.GetFrequency(out _frequency));
            // The stream's volume has a level per channel of what Windows converts the sound to — the device's channels, which a
            // mono sound on stereo speakers is not.
            WasapiStreams.Check(_volume.GetChannelCount(out uint levels));
            _levels = new float[levels];
        }

        public static Device Open(int rate, int channels, AutoResetEvent ready)
        {
            var endpoint = WasapiStreams.DefaultEndpoint(WasapiStreams.RenderFlow, WasapiStreams.MultimediaRole);
            var client = WasapiStreams.Open(endpoint, communications: false, rate, BufferMs, channels, eventDriven: true);
            try
            {
                WasapiStreams.Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
                return new Device(client, rate, channels);
            }
            catch
            {
                Marshal.ReleaseComObject(client);
                throw;
            }
        }

        public int BufferFrames { get; }

        /// <summary>The ring frame the stream's clock counts from: where the sound stood when it was last dropped.</summary>
        public long RingAtStart { get; set; }

        /// <summary>Frames the device has room for.</summary>
        public int Room
        {
            get
            {
                WasapiStreams.Check(_client.GetCurrentPadding(out uint padding));
                return BufferFrames - (int)padding;
            }
        }

        /// <summary>Frames played since the stream was last dropped, by its clock.</summary>
        public long PlayedFrames
        {
            get
            {
                WasapiStreams.Check(_clock.GetPosition(out ulong position, out _));
                return (long)(position * (ulong)_rate / _frequency);
            }
        }

        /// <summary>Moves up to <paramref name="room"/> frames of the feed into the device's buffer.</summary>
        public void Write(SoundFeed feed, int room)
        {
            int frames = Math.Min(room, feed.Available);
            if (frames == 0) return;
            WasapiStreams.Check(_render.GetBuffer((uint)frames, out IntPtr data));
            int taken = feed.Take(data, frames);
            WasapiStreams.Check(_render.ReleaseBuffer((uint)taken, 0));
        }

        public void Start()
        {
            if (_running || Room == BufferFrames) return;   // nothing queued: starting would only play silence
            WasapiStreams.Check(_client.Start());
            _running = true;
        }

        public void Stop()
        {
            if (!_running) return;
            WasapiStreams.Check(_client.Stop());
            _running = false;
        }

        /// <summary>Stops and drops what the device still holds; its clock starts again from zero.</summary>
        public void Drop()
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
            try { _client.Stop(); }
            catch (COMException) { }   // the device may already be gone
            Marshal.ReleaseComObject(_volume);
            Marshal.ReleaseComObject(_clock);
            Marshal.ReleaseComObject(_render);
            Marshal.ReleaseComObject(_client);
        }
    }
}
