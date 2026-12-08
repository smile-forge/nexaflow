namespace Nexaflow.Media.Audio;

/// <summary>
/// Interleaved sound from one sample rate to another, a buffer at a time, through a band-limited — windowed-sinc — filter: each
/// output frame is the input around its instant weighted by a sinc cut off just below the lower of the two rates' Nyquist
/// frequencies and shaped by a Kaiser window, so a rate brought down does not fold what it can no longer hold into what it can.
/// The filter is tabulated at <see cref="Phases"/> offsets between two input frames, and interpolated between them, once when the
/// converter is made; converting allocates nothing. Output instants step through the input exactly — a whole number of input
/// frames and a remainder over the output rate — so a long sound never drifts.
/// <para>
/// Fed with <see cref="Push"/> and drained with <see cref="Pull"/>, which gives what the input pushed so far is enough for;
/// <see cref="Finish"/> says the input is over, so its last frames come out. The input ahead of the first frame is silence.
/// </para>
/// </summary>
public sealed class SampleRateConverter
{
    /// <summary>Zero crossings of the sinc each side of an instant: the filter's length, and how steep its cut-off.</summary>
    private const int ZeroCrossings = 16;

    /// <summary>Offsets between two input frames the filter is tabulated at.</summary>
    private const int Phases = 256;

    /// <summary>The Kaiser window's shape: sidelobes about 85 dB down.</summary>
    private const double KaiserBeta = 8.6;

    /// <summary>Where the cut-off sits, as a fraction of the lower Nyquist frequency: the filter rolls off over the last 5%.</summary>
    private const double Rolloff = 0.95;

    private readonly int _channels;

    /// <summary>The input and output rates over their greatest common divisor: an output frame is <see cref="_step"/> /
    /// <see cref="_over"/> input frames on from the one before.</summary>
    private readonly int _step, _over;

    /// <summary>Input frames each side of an instant the filter reaches; it spans twice as many.</summary>
    private readonly int _half, _taps;

    /// <summary><see cref="Phases"/> + 1 rows of <see cref="_taps"/> weights, row p for an instant p / Phases past an input frame.</summary>
    private readonly float[] _table;

    /// <summary>The weights for one output frame, interpolated between two rows.</summary>
    private readonly float[] _kernel;

    /// <summary>Interleaved input; its first frame is input frame <see cref="_windowStart"/>.</summary>
    private readonly float[] _window;

    private int _windowFrames;
    private long _windowStart;

    /// <summary>The input frame the next output frame falls at or just after, and how far after: <see cref="_remainder"/> / <see cref="_over"/>.</summary>
    private long _at;

    private int _remainder;

    /// <summary>Input frames pushed since the converter was made or reset, the silence that flushes it not counted.</summary>
    private long _pushed;

    private long _given;
    private bool _finishing;

    /// <param name="blockFrames">The most frames one <see cref="Push"/> brings.</param>
    public SampleRateConverter(int fromRate, int toRate, int channels, int blockFrames = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fromRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(toRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockFrames);

        int divisor = GreatestCommonDivisor(fromRate, toRate);
        _step = fromRate / divisor;
        _over = toRate / divisor;
        _channels = channels;
        FromRate = fromRate;
        ToRate = toRate;

        double cutoff = Rolloff * Math.Min(1.0, (double)toRate / fromRate);   // in cycles per input frame, over a half
        _half = (int)Math.Ceiling(ZeroCrossings / cutoff);
        _taps = 2 * _half;
        _table = Tabulate(cutoff, _half, _taps);
        _kernel = new float[_taps];
        _window = new float[(_taps + _half + blockFrames) * channels];
        Reset();
    }

    public int FromRate { get; }

    public int ToRate { get; }

    /// <summary>The input has been <see cref="Finish">finished</see> and everything it makes has been pulled.</summary>
    public bool Finished => _finishing && _given >= OutputFor(_pushed);

    /// <summary>Starts again from silence, as if just made.</summary>
    public void Reset()
    {
        // The filter reaches _half - 1 frames back from the first instant: those are silence.
        _windowFrames = _half - 1;
        _windowStart = -_windowFrames;
        _window.AsSpan(0, _windowFrames * _channels).Clear();
        _at = 0;
        _remainder = 0;
        _pushed = 0;
        _given = 0;
        _finishing = false;
    }

    /// <summary>Takes whole input frames, interleaved, into the converter.</summary>
    /// <exception cref="InvalidOperationException">More was pushed than was pulled through — past the block it was made for.</exception>
    public void Push(ReadOnlySpan<float> interleaved)
    {
        if (_finishing) throw new InvalidOperationException("The input has been finished.");
        int frames = interleaved.Length / _channels;
        Append(interleaved[..(frames * _channels)]);
        _pushed += frames;
    }

    /// <summary>Says the input is over: silence follows it, so the frames near its end come out whole.</summary>
    public void Finish()
    {
        if (_finishing) return;
        Compact();
        int frames = _half + 1;
        if (_windowFrames + frames > _window.Length / _channels) throw new InvalidOperationException("Pull what was pushed before finishing.");
        _window.AsSpan(_windowFrames * _channels, frames * _channels).Clear();
        _windowFrames += frames;
        _finishing = true;
    }

    /// <summary>As many output frames as fit in <paramref name="interleaved"/> and the input pushed so far makes; how many samples — not
    /// frames — were written.</summary>
    public int Pull(Span<float> interleaved)
    {
        int frames = interleaved.Length / _channels, made = 0;
        long end = _finishing ? OutputFor(_pushed) : long.MaxValue;
        while (made < frames && _given < end && _at + _half < _windowStart + _windowFrames)
        {
            // The weights for an instant _remainder / _over of a frame past _at, between the two tabulated rows either side.
            float phase = (float)_remainder / _over * Phases;
            int row = (int)phase;
            float between = phase - row;
            var lower = _table.AsSpan(row * _taps, _taps);
            var upper = _table.AsSpan((row + 1) * _taps, _taps);
            for (int j = 0; j < _taps; j++) _kernel[j] = lower[j] + between * (upper[j] - lower[j]);

            int first = (int)(_at - _half + 1 - _windowStart) * _channels;
            for (int c = 0; c < _channels; c++)
            {
                float sum = 0;
                for (int j = 0, i = first + c; j < _taps; j++, i += _channels) sum += _window[i] * _kernel[j];
                interleaved[made * _channels + c] = sum;
            }

            made++;
            _given++;
            _remainder += _step;
            _at += _remainder / _over;
            _remainder %= _over;
        }
        return made * _channels;
    }

    private void Append(ReadOnlySpan<float> interleaved)
    {
        Compact();
        int frames = interleaved.Length / _channels;
        if (_windowFrames + frames > _window.Length / _channels)
            throw new InvalidOperationException("More was pushed than the converter holds: pull what it makes first.");
        interleaved.CopyTo(_window.AsSpan(_windowFrames * _channels));
        _windowFrames += frames;
    }

    /// <summary>Drops the input no output frame still to come reaches back to.</summary>
    private void Compact()
    {
        int spent = (int)Math.Min(_windowFrames, _at - _half + 1 - _windowStart);
        if (spent <= 0) return;
        _window.AsSpan(spent * _channels, (_windowFrames - spent) * _channels).CopyTo(_window);
        _windowFrames -= spent;
        _windowStart += spent;
    }

    /// <summary>How many output frames <paramref name="input"/> input frames make: one for each output instant before the input's end.</summary>
    private long OutputFor(long input) => (input * _over + _step - 1) / _step;

    /// <summary>
    /// The filter at every phase: row p, weight j is the windowed sinc at the distance from input frame (at - half + 1 + j) to an
    /// instant p / Phases past frame at. Each row is scaled to sum to one, so a constant comes through unchanged.
    /// </summary>
    private static float[] Tabulate(double cutoff, int half, int taps)
    {
        var table = new float[(Phases + 1) * taps];
        double norm = BesselI0(KaiserBeta);
        for (int p = 0; p <= Phases; p++)
        {
            var row = table.AsSpan(p * taps, taps);
            double sum = 0;
            for (int j = 0; j < taps; j++)
            {
                double t = (double)p / Phases + half - 1 - j;
                double u = t / half;
                double window = Math.Abs(u) >= 1 ? 0 : BesselI0(KaiserBeta * Math.Sqrt(1 - u * u)) / norm;
                double x = cutoff * t;
                double sinc = x == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
                double weight = cutoff * sinc * window;
                row[j] = (float)weight;
                sum += weight;
            }
            for (int j = 0; j < taps; j++) row[j] = (float)(row[j] / sum);
        }
        return table;
    }

    /// <summary>The modified Bessel function of the first kind, order zero — the Kaiser window's shape — by its power series.</summary>
    private static double BesselI0(double x)
    {
        double sum = 1, term = 1, quarter = x * x / 4;
        for (int k = 1; term > sum * 1e-12; k++)
        {
            term *= quarter / ((double)k * k);
            sum += term;
        }
        return sum;
    }

    private static int GreatestCommonDivisor(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }
}
