using Nexaflow.Features.Images.Model;
using Nexaflow.IO.Common.Video;
using Nexaflow.Media.Audio;
using Nexaflow.Media.Video;
using SkiaSharp;

namespace Nexaflow.Features.Images.Services;

/// <summary>How a slideshow's film is made: its frame, its rate, how long each picture shows and how long one dissolves into the next.</summary>
public sealed record SlideshowFilm(int Width, int Height, int FramesPerSecond, double SecondsEach, double Dissolve)
{
    /// <summary>1080p at 30 frames a second, six seconds a picture, a second's dissolve.</summary>
    public static SlideshowFilm FullHd { get; } = new(1920, 1080, 30, 6, 1);

    /// <summary>How far apart the pictures start: each shows for <see cref="SecondsEach"/>, the next coming in over its last <see cref="Dissolve"/>.</summary>
    public double Step => SecondsEach - Dissolve;

    public double SecondsFor(int pictures) => pictures <= 0 ? 0 : pictures * Step + Dissolve;
}

/// <summary>
/// A slideshow made into an MP4: each picture as edited, moving slowly across the frame (<see cref="KenBurns"/>) and dissolving into
/// the next, to a song where one is given — faded in at the start and out at the end, and from its beginning again where the film
/// outlasts it. Only the picture on show and the next are held, the next made ready while the one before it still shows, so a film of
/// a thousand photos takes no more memory than one of two.
/// </summary>
public static class SlideshowVideo
{
    /// <summary>How long the song takes to come up at the start, and to fade away at the end, in seconds.</summary>
    private const double FadeIn = 1, FadeOut = 2;

    /// <summary>The song as the film carries it: AAC at 48 kHz in stereo, whatever the file holds.</summary>
    private const int MusicRate = 48_000, MusicChannels = 2;

    /// <param name="pictures">Each picture to show, in order, made when the film reaches it; the film disposes of what each makes.</param>
    /// <param name="music">The song it plays to; none where null.</param>
    /// <param name="into">Where the MP4 is written: a stream that can seek.</param>
    public static async Task WriteAsync(SlideshowMedia media, IReadOnlyList<Func<CancellationToken, Task<SKImage>>> pictures, SlideshowFilm film, string? music, Stream into,
                                        IProgress<double>? progress, CancellationToken ct)
    {
        if (pictures.Count == 0) throw new ArgumentException("A film has at least one picture.", nameof(pictures));

        int frames = (int)Math.Ceiling(film.SecondsFor(pictures.Count) * film.FramesPerSecond);
        int samplesPerFrame = MusicRate / film.FramesPerSecond;
        double aspect = (double)film.Width / film.Height;
        var held = new Dictionary<int, Task<SKImage>>();
        Task<SKImage> Picture(int index) => held.TryGetValue(index, out var made) ? made : held[index] = pictures[index](ct);

        using var song = music is null ? null : new ConvertedSound(media.Songs.Open(music), MusicRate, MusicChannels);
        using var encoder = new Mp4Encoder(media.Films, into, film.Width, film.Height, film.FramesPerSecond,
                                           song is null ? null : new Mp4Audio(MusicRate, MusicChannels));
        using var frame = new SKBitmap(new SKImageInfo(film.Width, film.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(frame);
        var rgb = new byte[film.Width * film.Height * 3];
        var sound = new float[samplesPerFrame * MusicChannels];
        var pcm = new short[sound.Length];
        try
        {
            for (int f = 0; f < frames; f++)
            {
                ct.ThrowIfCancellationRequested();
                double t = (double)f / film.FramesPerSecond;
                int index = Math.Min(pictures.Count - 1, (int)(t / film.Step));
                double elapsed = t - index * film.Step;

                canvas.Clear(SKColors.Black);
                Draw(canvas, await Picture(index).ConfigureAwait(false), index, elapsed / film.SecondsEach, 1, film, aspect);
                if (index + 1 < pictures.Count)
                {
                    var next = Picture(index + 1);   // made ready while this one shows
                    if (elapsed > film.Step)
                    {
                        double coming = elapsed - film.Step;
                        Draw(canvas, await next.ConfigureAwait(false), index + 1, coming / film.SecondsEach, coming / film.Dissolve, film, aspect);
                    }
                }
                foreach (var gone in held.Keys.Where(k => k < index).ToList())
                {
                    (await held[gone].ConfigureAwait(false)).Dispose();
                    held.Remove(gone);
                }

                canvas.Flush();
                Rgb(frame, rgb);
                encoder.AddFrame(rgb);
                if (song is not null)
                {
                    Fill(song, sound);
                    Fade(sound, (double)f * samplesPerFrame, frames * (double)samplesPerFrame);
                    Quantise(sound, pcm);
                    encoder.AddAudio(pcm);
                }
                progress?.Report((f + 1.0) / frames);
            }
            encoder.Finish();
        }
        finally
        {
            foreach (var made in held.Values)
            {
                try { (await made.ConfigureAwait(false)).Dispose(); }
                catch (Exception) when (made.IsFaulted || made.IsCanceled) { }   // what failed or was called off has nothing to let go
            }
        }
    }

    /// <summary><paramref name="picture"/> framed where its move is <paramref name="progress"/> of the way through, over the whole frame.</summary>
    private static void Draw(SKCanvas canvas, SKImage picture, int seed, double progress, double opacity, SlideshowFilm film, double aspect)
    {
        var part = KenBurns.For(picture.Width, picture.Height, aspect, seed).At(progress);
        var source = SKRect.Create((float)(part.X * picture.Width), (float)(part.Y * picture.Height),
                                   (float)(part.Width * picture.Width), (float)(part.Height * picture.Height));
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1))) };
        canvas.DrawImage(picture, source, SKRect.Create(film.Width, film.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    /// <summary>The frame's pixels as the encoder takes them: three bytes a pixel, row by row.</summary>
    private static void Rgb(SKBitmap frame, byte[] rgb)
    {
        var rgba = frame.GetPixelSpan();
        int width = frame.Width, rowBytes = frame.RowBytes;
        for (int y = 0, o = 0; y < frame.Height; y++)
        {
            var row = rgba.Slice(y * rowBytes, width * 4);
            for (int x = 0; x < width; x++, o += 3)
            {
                rgb[o] = row[4 * x];
                rgb[o + 1] = row[4 * x + 1];
                rgb[o + 2] = row[4 * x + 2];
            }
        }
    }

    /// <summary>The next of the song, from its beginning again where it has ended; silence where it holds none.</summary>
    private static void Fill(ConvertedSound song, float[] sound)
    {
        int read = song.Read(sound);
        if (read < sound.Length)
        {
            song.Seek(0);
            read += song.Read(sound.AsSpan(read));
        }
        sound.AsSpan(read).Clear();
    }

    /// <summary>The song brought up over the film's first second and faded away over its last two.</summary>
    private static void Fade(float[] sound, double startSample, double totalSamples)
    {
        double fadeIn = FadeIn * MusicRate, fadeOut = FadeOut * MusicRate;
        for (int i = 0; i < sound.Length / MusicChannels; i++)
        {
            double at = startSample + i;
            float gain = (float)(Math.Min(1, at / fadeIn) * Math.Clamp((totalSamples - at) / fadeOut, 0, 1));
            if (gain >= 1) continue;
            for (int c = 0; c < MusicChannels; c++) sound[i * MusicChannels + c] *= gain;
        }
    }

    /// <summary>The sound as the encoder takes it: 16-bit, clipped at full scale.</summary>
    private static void Quantise(float[] sound, short[] pcm)
    {
        for (int i = 0; i < sound.Length; i++) pcm[i] = (short)Math.Clamp(sound[i] * 32767f, short.MinValue, short.MaxValue);
    }
}
