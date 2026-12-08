using System.Runtime.Versioning;

namespace Nexaflow.Media.Audio;

/// <summary>
/// A sound file opened as an <see cref="ISoundSource"/>, whatever it is stored as: Ogg Vorbis through NVorbis and Ogg Opus through
/// Concentus — which Windows does not read — and everything else (MP3, AAC, WMA, FLAC, WAV, …) through Media Foundation. What an
/// Ogg file carries is read from its first page, not guessed from its name. Every caller that hears or reads a song opens it here:
/// the audio player, its waveform and the clip a model listens to, and a slideshow's music and the film made of it. The path is a
/// file on this disk.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SoundFiles
{
    /// <summary>An Ogg page's fixed header, ahead of its segment table.</summary>
    private const int OggPageHeader = 27;

    /// <exception cref="System.Runtime.InteropServices.COMException">Windows cannot read the file as sound.</exception>
    /// <exception cref="InvalidDataException">An Ogg Vorbis or Opus file that cannot be decoded.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static ISoundSource Open(string path) => OggCodecOf(path) switch
    {
        OggCodec.Vorbis => Decoded(path, static p => new VorbisSound(p)),
        OggCodec.Opus   => Decoded(path, static p => new OpusSound(p)),
        _               => new MediaFoundationSound(path),
    };

    /// <summary>A decoder of our own opened on <paramref name="path"/>, its complaints about the file's contents as one exception.</summary>
    private static ISoundSource Decoded(string path, Func<string, ISoundSource> open)
    {
        try { return open(path); }
        catch (Exception failure) when (failure is not (IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            throw new InvalidDataException($"'{Path.GetFileName(path)}' cannot be decoded: {failure.Message}", failure);
        }
    }

    private enum OggCodec { NotOgg, Vorbis, Opus, Other }

    /// <summary>
    /// What the Ogg stream in a file carries, from its first page — the page header, its segment table, then the codec's
    /// identification header, which opens <c>\x01vorbis</c> or <c>OpusHead</c>.
    /// </summary>
    private static OggCodec OggCodecOf(string path)
    {
        Span<byte> head = stackalloc byte[OggPageHeader + byte.MaxValue + 8];
        int length;
        using (var file = File.OpenRead(path)) length = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var page = head[..length];
        if (page.Length < OggPageHeader || !page.StartsWith("OggS"u8)) return OggCodec.NotOgg;

        int body = OggPageHeader + page[OggPageHeader - 1];
        if (page.Length < body + 8) return OggCodec.Other;
        var id = page.Slice(body, 8);
        if (id.StartsWith("OpusHead"u8)) return OggCodec.Opus;
        if (id[0] == 1 && id[1..7].SequenceEqual("vorbis"u8)) return OggCodec.Vorbis;
        return OggCodec.Other;
    }
}
