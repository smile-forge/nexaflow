using System.Numerics;

namespace Nexaflow.Media.Audio;

/// <summary>
/// How loud each part of a sound's spectrum is, for bars to draw: a window of it shaped by a Hann window and put through a radix-2
/// FFT, its bins folded into bands spaced logarithmically from the lowest bin to the highest — each band its loudest bin — and each
/// band given as 0..1 over the loudest 60 dB, full scale near the top. Its working arrays are made once; measuring allocates nothing.
/// One caller at a time.
/// </summary>
public sealed class SoundSpectrum
{
    /// <summary>The range the bands span, quietest to full scale.</summary>
    private const float Decibels = 60f;

    private readonly int _length;
    private readonly float[] _hann, _cos, _sin, _re, _im;
    private readonly int[] _reversed;

    public SoundSpectrum(int windowLength = 1024)
    {
        if (windowLength < 2 || !BitOperations.IsPow2(windowLength))
            throw new ArgumentOutOfRangeException(nameof(windowLength), windowLength, "A window is a power of two samples long.");
        _length = windowLength;
        _hann = new float[windowLength];
        _re = new float[windowLength];
        _im = new float[windowLength];
        _cos = new float[windowLength / 2];
        _sin = new float[windowLength / 2];
        _reversed = new int[windowLength];

        int bits = BitOperations.Log2((uint)windowLength);
        for (int i = 0; i < windowLength; i++)
        {
            _hann[i] = (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / (windowLength - 1))));
            _reversed[i] = (int)(ReverseBits((uint)i) >> (32 - bits));
        }
        for (int k = 0; k < windowLength / 2; k++)
        {
            _cos[k] = (float)Math.Cos(2 * Math.PI * k / windowLength);
            _sin[k] = (float)-Math.Sin(2 * Math.PI * k / windowLength);
        }
    }

    /// <summary>How many samples a measure looks at.</summary>
    public int WindowLength => _length;

    /// <summary>Fills <paramref name="bands"/>, lowest frequency first, from the spectrum of <paramref name="samples"/>.</summary>
    /// <param name="samples">One channel's samples, the latest last: the last <see cref="WindowLength"/> are measured, and silence
    /// stands in ahead of fewer.</param>
    public void Measure(ReadOnlySpan<float> samples, Span<float> bands)
    {
        if (samples.Length > _length) samples = samples[^_length..];
        int offset = _length - samples.Length;
        for (int i = 0; i < _length; i++)
        {
            int at = _reversed[i];
            _re[i] = at < offset ? 0 : samples[at - offset] * _hann[at];
            _im[i] = 0;
        }
        Transform();
        Fold(bands);
    }

    /// <summary>The FFT in place, its input already in bit-reversed order, scaled by 1 / <see cref="WindowLength"/>.</summary>
    private void Transform()
    {
        for (int size = 2; size <= _length; size <<= 1)
        {
            int half = size >> 1, stride = _length / size;
            for (int start = 0; start < _length; start += size)
            {
                for (int k = 0; k < half; k++)
                {
                    float wr = _cos[k * stride], wi = _sin[k * stride];
                    int a = start + k, b = a + half;
                    float tr = wr * _re[b] - wi * _im[b], ti = wr * _im[b] + wi * _re[b];
                    _re[b] = _re[a] - tr;
                    _im[b] = _im[a] - ti;
                    _re[a] += tr;
                    _im[a] += ti;
                }
            }
        }
    }

    private void Fold(Span<float> bands)
    {
        int bins = _length / 2, count = bands.Length;
        float scale = 1f / _length;
        for (int b = 0; b < count; b++)
        {
            int lo = LowestBin(b, count, bins);
            int hi = Math.Max(LowestBin(b + 1, count, bins), lo + 1);
            float loudest = 0;
            for (int i = lo; i < hi && i < bins; i++)
            {
                float magnitude = MathF.Sqrt(_re[i] * _re[i] + _im[i] * _im[i]) * scale;
                if (magnitude > loudest) loudest = magnitude;
            }
            float db = 20f * MathF.Log10(loudest + 1e-6f);
            bands[b] = Math.Clamp((db + Decibels) / Decibels, 0f, 1f);
        }
    }

    /// <summary>The first bin of band <paramref name="band"/> of <paramref name="count"/>, on a log scale from bin 1 to <paramref name="bins"/>.</summary>
    private static int LowestBin(int band, int count, int bins) => (int)Math.Round(Math.Pow(bins, (double)band / count));

    private static uint ReverseBits(uint value)
    {
        value = ((value >> 1) & 0x55555555) | ((value & 0x55555555) << 1);
        value = ((value >> 2) & 0x33333333) | ((value & 0x33333333) << 2);
        value = ((value >> 4) & 0x0F0F0F0F) | ((value & 0x0F0F0F0F) << 4);
        value = ((value >> 8) & 0x00FF00FF) | ((value & 0x00FF00FF) << 8);
        return (value >> 16) | (value << 16);
    }
}
