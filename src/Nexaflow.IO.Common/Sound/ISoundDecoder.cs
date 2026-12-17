namespace Nexaflow.IO.Common.Sound;

/// <summary>
/// The sound files this OS decodes with its own codecs — MP3, AAC, WMA, FLAC, WAV, whatever it has a decoder for — at each file's own
/// rate and channel count.
/// </summary>
public interface ISoundDecoder
{
    /// <summary>The sound in the file at <paramref name="path"/>, a file on this disk, from its start.</summary>
    /// <exception cref="InvalidDataException">The system cannot read the file as sound, or a later read finds it damaged.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    ISoundSource Open(string path);
}
