namespace Nexaflow.IO.Common.Sound;

/// <summary>What a stream to the speakers is for, which picks the device the system plays it on.</summary>
public enum SoundRole
{
    /// <summary>Music and film: the default device for media.</summary>
    Media,

    /// <summary>A voice talking back, in a spoken conversation: the default device for the system's own sounds and voices.</summary>
    Voice,
}

/// <summary>
/// The sound devices this OS plays to and records from, as shared streams of 32-bit float samples at the rate and channel count the
/// caller asks for — the system converts them to the device's own. What a player or a spoken conversation does with them — what it
/// queues, when it pauses, where the listener is — is the caller's; these are only the streams. Every failure is a
/// <see cref="SoundDeviceException"/>.
/// </summary>
public interface ISoundDevices
{
    /// <summary>
    /// A stream to the default speakers for <paramref name="role"/>, holding <paramref name="buffer"/> of sound, stopped. Where
    /// <paramref name="ready"/> is given the stream signals it each time the device wants more.
    /// </summary>
    /// <exception cref="SoundDeviceException">There are no speakers, or they will not open.</exception>
    ISoundOutput OpenOutput(SoundRole role, int sampleRate, int channels, TimeSpan buffer, EventWaitHandle? ready = null);

    /// <summary>
    /// The default microphone for a conversation, mono, through the system's voice processing — echo cancellation, noise suppression
    /// and gain control — with the speakers <paramref name="echoReference"/> names (<see cref="ISoundOutput.EndpointId"/>) as what its
    /// echo canceller takes away. Stopped.
    /// </summary>
    /// <exception cref="SoundDeviceException">There is no microphone, or it will not open.</exception>
    ISoundCapture OpenVoiceCapture(int sampleRate, TimeSpan buffer, string echoReference);

    /// <summary>
    /// Calls <paramref name="changed"/> when another device becomes the default for <paramref name="role"/> — the listener chose it,
    /// or the one in use went away — on a thread of the system's own, until disposed.
    /// </summary>
    IDisposable WatchDefaultOutput(SoundRole role, Action changed);

    /// <summary>
    /// Puts the calling thread in the system's scheduling for playback, so its wake-ups come on time under load, until disposed. Where
    /// the system has none the thread carries on as it was.
    /// </summary>
    IDisposable SchedulePlayback();
}

/// <summary>
/// A shared stream to the speakers: a ring the device plays from, written a stretch at a time, with a clock of what it has played.
/// Used from one thread at a time.
/// </summary>
public interface ISoundOutput : IDisposable
{
    /// <summary>The device the stream plays on, as <see cref="ISoundDevices.OpenVoiceCapture"/> takes it for its echo reference.</summary>
    string EndpointId { get; }

    /// <summary>How many frames the stream's buffer holds.</summary>
    int BufferFrames { get; }

    /// <summary>How many frames the buffer has room for now.</summary>
    int Room { get; }

    /// <summary>Frames played since the stream was made or last <see cref="Reset"/>, by its clock.</summary>
    long PlayedFrames { get; }

    /// <summary>
    /// The next <paramref name="frames"/> of the buffer to write into, at most <see cref="Room"/>; the stream takes them up at
    /// <see cref="EndWrite"/>, and the span is not touched after it.
    /// </summary>
    Span<float> BeginWrite(int frames);

    /// <summary>Hands the first <paramref name="frames"/> of what <see cref="BeginWrite"/> gave to the device.</summary>
    void EndWrite(int frames);

    void Start();

    void Stop();

    /// <summary>Drops what the buffer still holds; stopped first. The clock starts again from 0.</summary>
    void Reset();

    /// <summary>The stream's own volume, 0 (silent) to 1 (as written) on every channel: it changes what is already queued too.</summary>
    void SetVolume(float level);
}

/// <summary>A microphone's stream, read a packet at a time as the device delivers them. Used from one thread at a time.</summary>
public interface ISoundCapture : IDisposable
{
    /// <summary>Whether the system reports echo cancellation on the stream — without it, a voice played back is heard again.</summary>
    bool CancelsEcho { get; }

    void Start();

    void Stop();

    /// <summary>How many frames the next packet holds; 0 while none is waiting.</summary>
    int NextPacketFrames();

    /// <summary>The next packet into <paramref name="into"/>, which holds at least <see cref="NextPacketFrames"/> frames: silence as 0.</summary>
    void ReadPacket(Span<float> into);
}

/// <summary>A sound device that cannot be opened or used: none there, or the system refused it.</summary>
public class SoundDeviceException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>The device a stream was on went away, or was reconfigured: the stream is done with, and the default one opened afresh.</summary>
public sealed class SoundDeviceLostException(string message, Exception? inner = null) : SoundDeviceException(message, inner);
