using System.Runtime.InteropServices;
using LibVLCSharp;
using Nexaflow.Features.Video.Interop;
using Nexaflow.Features.Video.Rendering;
using Nexaflow.IO.Common;
using VlcMedia = LibVLCSharp.Media;
using VlcMediaPlayer = LibVLCSharp.MediaPlayer;

namespace Nexaflow.Features.Video.Models;

/// <summary>A still taken from the video: the PNG it is encoded as, and where in the video it was taken.</summary>
public sealed record VideoStill(byte[] Png, TimeSpan At);

/// <summary>
/// One video's libVLC engine: the player, the media it plays and the sink its frames are decoded into. Opened once, off the UI
/// thread; driven by the page's commands; torn down in order when the page closes.
/// <para>
/// Its events are raised on libVLC's own threads — whoever shows what they say marshals them. Keyframes and captured frames are
/// decoded on short-lived media of their own, never the player's, so taking a still never disturbs playback.
/// </para>
/// </summary>
public sealed class VideoPlayer : IDisposable
{
    private readonly bool _hardwareDecoding;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _workGate = new();
    private readonly List<Task> _work = [];
    private Task? _opening;

    /// <summary>The libVLC the open videos share (<see cref="VlcInit.Engine"/>), held while this player's media is open; null before and after.</summary>
    private LibVLC? _libVlc;

    /// <summary>This player's hold on the shared libVLC, let go once everything made on it is released.</summary>
    private IdleShared<LibVLC>.Lease? _engine;
    private VlcMediaPlayer? _mp;
    private VlcMedia? _media;
    private VlcVideoSink? _sink;
    private Uri? _mediaUri;
    private int _volume = 100;
    private long? _pendingSeekMs;    // a seek asked for before playback started → applied on the first Playing
    private bool _disposed;

    public VideoPlayer(bool hardwareDecoding) => _hardwareDecoding = hardwareDecoding;

    /// <summary>The playback time moved on, in milliseconds.</summary>
    public event Action<long>? TimeChanged;

    /// <summary>The length libVLC now gives the video, in milliseconds.</summary>
    public event Action<long>? LengthChanged;

    public event Action? Playing;
    public event Action? Paused;
    public event Action? Stopped;

    /// <summary>libVLC could not go on playing.</summary>
    public event Action? Failed;

    /// <summary>The decoded picture, once the engine is open.</summary>
    public IVideoFrames? Frames => _sink;

    /// <summary>
    /// The length of the media, in milliseconds: as parsed, then as libVLC says it is once it plays; 0 before it is opened. Kept rather
    /// than asked of the media, which is freed on another thread once the player is disposed.
    /// </summary>
    public long DurationMs { get; private set; }

    /// <summary>The playback position, in milliseconds.</summary>
    public long TimeMs => Guard(() => _mp is { IsSeekable: false } && _pendingSeekMs is { } asked ? asked : _mp?.Time ?? 0);

    public bool IsPlaying => Guard(() => _mp?.IsPlaying ?? false);

    /// <summary>The picture's own size, as the parsed media gives it; 0 when it gave none.</summary>
    public uint VideoWidth { get; private set; }
    public uint VideoHeight { get; private set; }

    // ── Opening ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds the engine over the file at <paramref name="localPath"/> — a file on this disk — and parses it, all off the calling
    /// thread, then reads what the parse found. Throws what opening throws; a cancelled open throws <see cref="OperationCanceledException"/>.
    /// </summary>
    [LocalDiskOnly("libVLC opens the media by its path on this disk")]
    public async Task<MediaDescription> OpenAsync(string localPath, string fileName, string container, long? size, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, ct);
        _mediaUri = new Uri(localPath);

        // Building, parsing and reading what the parse found are one piece of work teardown waits for, so a page closed while its
        // video opens never frees the engine under the parse, nor the media while it is read: libVLC ends the process over a media freed.
        Task<MediaDescription> opening;
        lock (_workGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
                _opening = opening = Task.Run(async () =>
                {
                    var media     = await BuildAndParseAsync(linked.Token).ConfigureAwait(false);
                    var described = MediaInfoReader.Read(media, fileName, container, size);
                    DurationMs  = media.Duration;
                    VideoWidth  = described.VideoWidth;
                    VideoHeight = described.VideoHeight;
                    return described;
                }, linked.Token);
        }
        return await opening.ConfigureAwait(false);
    }

    /// <summary>
    /// How long a parse of the file waits for libVLC's preparser: a file on this disk that has not been read by then will not be, and
    /// waiting without end left a video's page opening forever behind a preparser that never answered.
    /// </summary>
    private const int ParseTimeoutMs = 10_000;

    private async Task<VlcMedia> BuildAndParseAsync(CancellationToken ct)
    {
        _engine = VlcInit.Engine.Acquire();
        var libVlc = _libVlc = _engine.Value;
        var mp     = _mp     = new VlcMediaPlayer(libVlc) { EnableHardwareDecoding = _hardwareDecoding };
        mp.SetVolume(_volume);
        _sink = new VlcVideoSink(mp);
        var media = _media = new VlcMedia(_mediaUri!);

        mp.TimeChanged      += OnTimeChanged;
        mp.LengthChanged    += OnLengthChanged;
        mp.Playing          += OnPlaying;
        mp.Paused           += OnPaused;
        mp.Stopped          += OnStopped;
        mp.EncounteredError += OnEncounteredError;
        mp.Media = media;

        await media.ParseAsync(libVlc, MediaParseOptions.ParseLocal, ParseTimeoutMs, ct).ConfigureAwait(false);
        return media;
    }

    // ── Transport ───────────────────────────────────────────────────────────

    /// <summary>Pauses a playing video, resumes a paused one, and starts one not started or ended.</summary>
    public void TogglePlayback() => Act(mp =>
    {
        if (mp.IsPlaying)       mp.SetPause(true);
        else if (mp.IsSeekable) mp.SetPause(false);
        else                    mp.Play();
    });

    public void Pause() => Act(mp => { if (mp.IsPlaying) mp.SetPause(true); });

    /// <summary>Moves the playhead by <paramref name="milliseconds"/>, back when negative.</summary>
    public void JumpBy(long milliseconds) => Act(mp => mp.JumpTime(milliseconds));

    /// <summary>Moves the playhead to <paramref name="milliseconds"/> (clamped to the media) while the stream can seek;
    /// <paramref name="fast"/> lands on the nearest keyframe, as dragging the scrubber wants.</summary>
    public void SeekTo(long milliseconds, bool fast) => Act(mp =>
    {
        var duration = DurationMs;
        if (duration <= 0) return;

        var target = Math.Clamp(milliseconds, 0, duration);
        if (mp.IsSeekable) mp.SetTime(target, fast);
        else
        {
            // Nothing is playing yet, so there is no input to move: the place is kept for when there is, and is where the video stands till then.
            _pendingSeekMs = target;
            TimeChanged?.Invoke(target);
        }
    });

    /// <summary>Goes to <paramref name="milliseconds"/> precisely. A stream not yet started is started and taken there once its first
    /// frame is up, rather than seeking a decoder with no output.</summary>
    public void PlayFrom(long milliseconds) => Act(mp =>
    {
        if (mp.IsSeekable) mp.SetTime(milliseconds, fast: false);
        else { _pendingSeekMs = milliseconds; mp.Play(); }
    });

    /// <summary>Sets the volume, 0–100; kept, and given again once playback starts, since libVLC builds its audio output only then.</summary>
    public void SetVolume(int volume)
    {
        _volume = Math.Clamp(volume, 0, 100);
        Act(mp => mp.SetVolume(_volume));
    }

    /// <summary>Mutes or unmutes, and says which it now is.</summary>
    public bool ToggleMute() => Guard(() =>
    {
        if (_mp is null) return false;
        _mp.ToggleMute();
        return _mp.Mute;
    });

    public void SetRate(double rate) => Act(mp => mp.SetRate((float)rate));

    // ── Subtitles ───────────────────────────────────────────────────────────

    /// <summary>The text tracks the player has now, with "Off" first, the one shown marked; just "Off" before the engine is open.</summary>
    public IReadOnlyList<SubtitleTrackOption> SubtitleTracks(string offLabel, Func<int, string> unnamed)
    {
        var tracks = new List<SubtitleTrackOption> { new(null, offLabel) { IsShown = true } };
        if (_mp is null) return tracks;

        MediaTrackList? list = null;
        try
        {
            list = _mp.Tracks(TrackType.Text);
            if (list is null) return tracks;
            int n = 0;
            foreach (var tr in MediaInfoReader.Tracks(list))
            {
                n++;
                tracks.Add(new SubtitleTrackOption(tr.Id, MediaInfoReader.FirstNonEmpty(tr.Name, tr.Description, tr.Language) ?? unnamed(n))
                           { IsShown = tr.Selected });
            }
            if (!tracks.Skip(1).Any(t => t.IsShown)) tracks[0] = tracks[0] with { IsShown = true };
        }
        catch { /* the tracks could not be listed: "Off" stands alone */ }
        finally { (list as IDisposable)?.Dispose(); }
        return tracks;
    }

    /// <summary>Shows the text track <paramref name="id"/>, or none for null.</summary>
    public void SelectSubtitle(string? id) => Act(mp =>
    {
        if (id is null) mp.Unselect(TrackType.Text);
        else            mp.Select(TrackType.Text, id);
    });

    // ── Stills (each on its own short-lived media — never the player's) ─────

    /// <summary>
    /// Takes <paramref name="count"/> stills spread evenly over the video, each handed to <paramref name="found"/> as it is decoded,
    /// in order; a still that will not decode is skipped. Runs off the calling thread, and the engine is not torn down under it.
    /// </summary>
    public Task SampleKeyframesAsync(int count, uint width, uint height, Func<VideoStill, Task> found) =>
        Track(async () =>
        {
            // The engine taken once, as the work starts: teardown lets go of the player's hold on it, and waits for this work before
            // the engine may be released.
            var ct = _cts.Token;
            if (_libVlc is not { } libVlc || _mediaUri is null) return;

            using var thumbMedia = new VlcMedia(_mediaUri);
            long durMs;
            try
            {
                await thumbMedia.ParseAsync(libVlc, MediaParseOptions.ParseLocal, ParseTimeoutMs, ct).ConfigureAwait(false);
                durMs = thumbMedia.Duration;
            }
            catch (OperationCanceledException) { return; }
            catch { durMs = 0; }

            if (durMs <= 0) durMs = DurationMs;
            if (durMs <= 0) return;

            for (int i = 0; i < count; i++)
            {
                // Called off between thumbnails, never during one: a thumbnail request cancelled while libVLC is completing it
                // corrupts the heap. Each runs to its end — bounded by its own timeout — and the page closing waits that out.
                if (ct.IsCancellationRequested) return;
                long t = (long)((i + 0.5) / count * durMs);
                try
                {
                    using var pic = await thumbMedia
                        .GenerateThumbnailAsync(libVlc, t, ThumbnailerSeekSpeed.Fast, width, height, crop: false, PictureType.Png, 3000, CancellationToken.None)
                        .ConfigureAwait(false);
                    if (ct.IsCancellationRequested) return;
                    if (PictureBytes(pic) is { } png) await found(new VideoStill(png, TimeSpan.FromMilliseconds(t))).ConfigureAwait(false);
                }
                catch { /* skip a frame that won't decode */ }
            }
        });

    /// <summary>
    /// Decodes the frame at the playback position, at the picture's own size but at most <paramref name="widest"/> pixels wide, as a
    /// PNG; null when no frame could be had.
    /// </summary>
    public Task<VideoStill?> CaptureAsync(uint widest, CancellationToken ct) =>
        Track(async () =>
        {
            // The engine taken once, as in SampleKeyframesAsync; and the request, once made, left to finish — cancelled while libVLC
            // completes it, it corrupts the heap — with what it brings dropped if the capture was called off meanwhile.
            if (_libVlc is not { } libVlc || _mediaUri is null) return null;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, ct);
            if (linked.IsCancellationRequested) return null;
            long t = TimeMs;

            uint w = VideoWidth > 0 ? Math.Min(VideoWidth, widest) : Math.Min(1280u, widest);
            uint h = VideoWidth > 0 && VideoHeight > 0
                ? (uint)Math.Round(VideoHeight * (w / (double)VideoWidth))
                : 720u;

            using var capMedia = new VlcMedia(_mediaUri);
            using var pic = await capMedia
                .GenerateThumbnailAsync(libVlc, t, ThumbnailerSeekSpeed.Precise, w, h, crop: false, PictureType.Png, 5000, CancellationToken.None)
                .ConfigureAwait(false);
            if (linked.IsCancellationRequested) return null;
            return PictureBytes(pic) is { } png ? new VideoStill(png, TimeSpan.FromMilliseconds(t)) : null;
        });

    /// <summary>Copies a PNG-typed <see cref="Picture"/>'s encoded bytes out of the native buffer.</summary>
    private static byte[]? PictureBytes(Picture? pic)
    {
        if (pic is null) return null;
        var (ptr, len) = pic.Buffer;
        long n = (long)(ulong)len;
        if (ptr == IntPtr.Zero || n <= 0) return null;
        var bytes = new byte[n];
        Marshal.Copy(ptr, bytes, 0, (int)n);
        return bytes;
    }

    // ── Engine events (libVLC threads) ──────────────────────────────────────

    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e) => TimeChanged?.Invoke(e.Time);

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
    {
        var length = Guard(() => _mp?.Length ?? 0);
        if (length > 0) DurationMs = length;
        LengthChanged?.Invoke(length);
    }

    private void OnPlaying(object? sender, EventArgs e)
    {
        Act(mp =>
        {
            mp.SetVolume(_volume);
            if (_pendingSeekMs is { } ms && mp.IsSeekable)
            {
                _pendingSeekMs = null;
                mp.SetTime(ms, fast: false);
            }
        });
        Playing?.Invoke();
    }

    private void OnPaused(object? sender, EventArgs e)  => Paused?.Invoke();
    private void OnStopped(object? sender, EventArgs e) => Stopped?.Invoke();
    private void OnEncounteredError(object? sender, EventArgs e) => Failed?.Invoke();

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>Runs <paramref name="action"/> on the player when there is one. libVLC refuses some calls in some states (seeking a
    /// stream that has ended, say) by throwing; a refused transport command leaves playback as it was.</summary>
    private void Act(Action<VlcMediaPlayer> action)
    {
        if (_disposed || _mp is not { } mp) return;
        try { action(mp); } catch { /* refused in this state: nothing changes */ }
    }

    private static T Guard<T>(Func<T> read)
    {
        try { return read(); } catch { return default!; }
    }

    /// <summary>Runs <paramref name="work"/> off the calling thread, kept so teardown waits for it before freeing the engine.</summary>
    private Task Track(Func<Task> work) => Track<object?>(async () => { await work().ConfigureAwait(false); return null; });

    private Task<T> Track<T>(Func<Task<T>> work)
    {
        lock (_workGate)
        {
            if (_disposed) return Task.FromResult<T>(default!);
            var run = Task.Run(work);
            _work.Add(run);
            _work.RemoveAll(t => t.IsCompleted);
            return run;
        }
    }

    // ── Teardown ────────────────────────────────────────────────────────────

    /// <summary>
    /// Stops raising events at once, and releases the engine in the background, in order: the player stopped, then — once libVLC's
    /// video output is provably gone — the sink's buffers, then the stills still decoding, then the media and the engine. libVLC 4's
    /// <c>Stop()</c> is asynchronous, so freeing the sink without waiting raced the decode thread into freed memory.
    /// </summary>
    public void Dispose()
    {
        Task[] work;
        Task opening;
        lock (_workGate)
        {
            if (_disposed) return;
            _disposed = true;
            work = [.. _work];
            opening = _opening ?? Task.CompletedTask;
        }

        // Nothing is raised from here on, and the opening still under way is cancelled.
        TimeChanged = null; LengthChanged = null; Playing = null; Paused = null; Stopped = null; Failed = null;
        try { _cts.Cancel(); } catch { }

        _ = Task.Run(async () =>
        {
            try { await opening.ConfigureAwait(false); } catch { /* cancelled or failed: what it built is released all the same */ }

            var mp = _mp;
            var sink = _sink;
            var media = _media;
            var engine = _engine;
            _mp = null; _sink = null; _media = null; _libVlc = null; _engine = null;

            if (mp is not null)
            {
                mp.TimeChanged      -= OnTimeChanged;
                mp.LengthChanged    -= OnLengthChanged;
                mp.Playing          -= OnPlaying;
                mp.Paused           -= OnPaused;
                mp.Stopped          -= OnStopped;
                mp.EncounteredError -= OnEncounteredError;
            }

            if (mp is not null)
            {
                try { mp.Stop(); } catch { }

                // Bounded, so a stuck engine can't hang teardown; mp.Dispose() then destroys any residual output.
                if (sink is { HasOutput: true })
                {
                    try { await Task.WhenAny(sink.OutputStopped, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false); }
                    catch { }
                }

                try { mp.Dispose(); } catch { }
            }

            try { sink?.Dispose(); } catch { }

            // A still may be inside a native thumbnail call on the engine — wait it out (already cancelled) before freeing it.
            try { await Task.WhenAll(work).ConfigureAwait(false); } catch { }

            try { media?.Dispose(); }  catch { }
            engine?.Dispose();   // the engine is shared: let go, released once no video has held it for a while

            try { _cts.Dispose(); }    catch { }
        });
    }
}
