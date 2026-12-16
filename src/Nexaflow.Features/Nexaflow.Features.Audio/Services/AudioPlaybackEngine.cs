using System;
using Nexaflow.IO.Common.Sound;
using Nexaflow.Media.Audio;

namespace Nexaflow.Features.Audio.Services;

/// <summary>
/// The player's transport over one track at a time: load, play, pause, stop, seek and volume through a tapped
/// <see cref="SoundPlayback"/>, and the spectrum bands of what was just heard. Playback, its decoding and its device are
/// <c>Nexaflow.Media</c>'s, each on a thread of its own, so no UI toolkit is involved in playing; the bands are measured when the
/// page asks for them — on its render tick — from the stretch the listener has just heard, so nothing is computed for a page
/// that is not drawing. Created lazily by the view-model (no device is touched until the user plays something), and disposed when
/// the tab closes.
/// </summary>
public sealed class AudioPlaybackEngine : IDisposable
{
    private readonly ISoundDevices _speakers;
    private readonly SoundFiles _songs;

    private readonly SoundSpectrum _spectrum = new();
    private readonly float[] _heard;

    /// <summary>Two arrays of bands, filled in turn: each measure is a new value for the page to draw, and none is allocated.</summary>
    private float[] _bands = [], _drawn = [];

    private SoundPlayback? _playback;
    private float _volume = 0.8f;

    /// <param name="speakers">The speakers a track is played to.</param>
    /// <param name="songs">How a track's file is opened as sound.</param>
    public AudioPlaybackEngine(ISoundDevices speakers, SoundFiles songs)
    {
        _speakers = speakers;
        _songs = songs;
        _heard = new float[_spectrum.WindowLength];
    }

    /// <summary>Raised on the playback thread when a track plays to its end (drives auto-advance).</summary>
    public event Action? PlaybackEnded;

    /// <summary>Raised on the playback thread when playback stops without reaching the end: the track could not be decoded
    /// further, or there are no speakers left to play to.</summary>
    public event Action<Exception>? PlaybackFailed;

    public bool IsPlaying => _playback?.IsPlaying == true;

    public bool HasMedia => _playback is not null;

    public TimeSpan Position => _playback?.Position ?? TimeSpan.Zero;

    public TimeSpan Duration => _playback?.Length ?? TimeSpan.Zero;

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_playback is not null) _playback.Volume = _volume;
        }
    }

    /// <summary>Loads <paramref name="path"/> — a file on this disk — ready to play, replacing any current track.</summary>
    /// <exception cref="Exception">The track cannot be decoded, or there are no speakers to play it to.</exception>
    public void Load(string path, int bandCount)
    {
        Release();
        var playback = new SoundPlayback(_speakers, _songs.Open(path), tapped: true) { Volume = _volume };
        playback.Ended += OnEnded;
        playback.Failed += OnFailed;
        _playback = playback;
        if (_bands.Length != bandCount)
        {
            _bands = new float[bandCount];
            _drawn = new float[bandCount];
        }
    }

    public void Play() => _playback?.Play();

    public void Pause() => _playback?.Pause();

    /// <summary>Pauses and goes back to the start.</summary>
    public void Stop()
    {
        _playback?.Pause();
        _playback?.Seek(TimeSpan.Zero);
    }

    /// <summary>Seeks the current track, kept within its length. Safe while playing or paused.</summary>
    public void Seek(TimeSpan position) => _playback?.Seek(position);

    /// <summary>
    /// The spectrum of what was just heard, a band per bar, lowest first — empty when there is nothing heard to measure. The array
    /// is the engine's, filled again on the measure after next.
    /// </summary>
    public float[] MeasureBands()
    {
        if (_playback is null || _bands.Length == 0 || !_playback.CopyHeard(_heard)) return [];
        (_bands, _drawn) = (_drawn, _bands);
        _spectrum.Measure(_heard, _drawn);
        return _drawn;
    }

    /// <summary>Lets go of the device and the track, releasing the file (needed before tags are written).</summary>
    public void Release()
    {
        if (_playback is null) return;
        _playback.Ended -= OnEnded;
        _playback.Failed -= OnFailed;
        _playback.Dispose();
        _playback = null;
    }

    public void Dispose() => Release();

    private void OnEnded() => PlaybackEnded?.Invoke();

    private void OnFailed(Exception failure) => PlaybackFailed?.Invoke(failure);
}
