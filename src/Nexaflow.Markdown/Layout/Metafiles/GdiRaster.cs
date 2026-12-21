namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// Raster operations drawn into one rectangle in turn — a mask and its picture, or a picture exclusive-ored in, masked, and exclusive-ored
/// again — worked out together, bit by bit, as GDI's truth tables say, before anything is drawn. A raster operation is a function of the
/// destination's bits, and a run of them is one function too: each bit of each channel of each pixel ends as nought, one, the destination's
/// own or its inverse. What comes out is drawn without knowing the destination — where the run leaves it as it was, nothing is drawn, so
/// the page shows; where the run sets a colour whatever was there, that colour is drawn; between the two, the colour drawn over the
/// destination as far as the run lets it through.
/// </summary>
internal sealed class GdiRaster
{
    /// <summary>The source copied as it is: what a bitmap set straight onto the device is drawn by.</summary>
    public const uint SourceCopy = 0x00CC0020;

    // For each channel of each pixel, what each bit ends as where the destination's bit is nought (_zero) and where it is one (_one).
    private readonly byte[] _zero;
    private readonly byte[] _one;

    /// <summary>A run over a grid of <paramref name="across"/> by <paramref name="down"/> pixels, each left as it is.</summary>
    public GdiRaster(int across, int down)
    {
        Across = across;
        Down = down;
        _zero = new byte[across * down * 3];
        _one = new byte[across * down * 3];
        Array.Fill(_one, (byte)0xFF);
    }

    public int Across { get; }

    public int Down { get; }

    /// <summary>
    /// The raster operation <paramref name="operation"/> worked into the run: its source the pixels given — four bytes each, blue, green,
    /// red, as many as the grid — or none, its pattern the colour given, 0x00BBGGRR.
    /// </summary>
    public void Apply(uint operation, byte[]? source, uint pattern)
    {
        var table = (operation >> 16) & 0xFF;

        // For each channel, what an operation makes of each bit of the source byte where the destination's is nought and where it is one.
        Span<byte> patterns = [(byte)(pattern >> 16), (byte)(pattern >> 8), (byte)pattern];
        var zeroOf = new byte[3, 256];
        var oneOf = new byte[3, 256];
        for (var channel = 0; channel < 3; channel++)
            for (var value = 0; value < 256; value++)
            {
                int zero = 0, one = 0;
                for (var bit = 0; bit < 8; bit++)
                {
                    var index = (((patterns[channel] >> bit) & 1) << 2) | (((value >> bit) & 1) << 1);
                    zero |= (int)((table >> index) & 1) << bit;
                    one |= (int)((table >> (index | 1)) & 1) << bit;
                }

                zeroOf[channel, value] = (byte)zero;
                oneOf[channel, value] = (byte)one;
            }

        var count = Across * Down;
        for (var pixel = 0; pixel < count; pixel++)
            for (var channel = 0; channel < 3; channel++)
            {
                var value = source is null ? 0 : source[(pixel * 4) + channel];
                var (zero, one) = (zeroOf[channel, value], oneOf[channel, value]);
                var at = (pixel * 3) + channel;

                // Applied after what the run already does: each bit where the destination began nought, and where one, carried on through it.
                var (wasZero, wasOne) = (_zero[at], _one[at]);
                _zero[at] = (byte)((wasZero & one) | (~wasZero & zero));
                _one[at] = (byte)((wasOne & one) | (~wasOne & zero));
            }
    }

    /// <summary>
    /// What the run comes to, as up to three layers of pixels, blue, green, red and alpha, multiplied in: one drawn over the destination as
    /// usual; one it multiplies — where the run darkens each channel by its own share; and one differenced with it — where it inverts.
    /// Null for a layer with nothing in it.
    /// </summary>
    public (LayoutPixels? Over, LayoutPixels? Multiplied, LayoutPixels? Differenced) Layers()
    {
        var count = Across * Down;
        byte[]? over = null, multiplied = null, differenced = null;
        for (var pixel = 0; pixel < count; pixel++)
        {
            var at = pixel * 3;
            var (zeroB, zeroG, zeroR) = (_zero[at], _zero[at + 1], _zero[at + 2]);
            var (oneB, oneG, oneR) = (_one[at], _one[at + 1], _one[at + 2]);

            // Where the destination's black is kept black and its white white, each channel is the destination let through by
            // (one - zero) / 255 and the colour zero added: a colour over it, at the opacity that lets that much through.
            if (oneB >= zeroB && oneG >= zeroG && oneR >= zeroR)
            {
                var (throughB, throughG, throughR) = (oneB - zeroB, oneG - zeroG, oneR - zeroR);
                if (throughB == 255 && throughG == 255 && throughR == 255) continue;

                var spread = Math.Max(throughB, Math.Max(throughG, throughR)) - Math.Min(throughB, Math.Min(throughG, throughR));
                if (spread > 26 && zeroB == 0 && zeroG == 0 && zeroR == 0)
                {
                    Put(multiplied ??= new byte[count * 4], pixel, oneB, oneG, oneR, 255);
                    continue;
                }

                var alpha = 255 - ((throughB + throughG + throughR) / 3);
                Put(over ??= new byte[count * 4], pixel, (byte)Math.Min(zeroB, alpha), (byte)Math.Min(zeroG, alpha), (byte)Math.Min(zeroR, alpha), (byte)alpha);
                continue;
            }

            // Where it inverts the destination — its black made light, its white dark — differenced with the light it makes of black.
            Put(differenced ??= new byte[count * 4], pixel, zeroB, zeroG, zeroR, 255);
        }

        LayoutPixels? Of(byte[]? bytes) => bytes is null ? null : new LayoutPixels(bytes, Across, Down, LayoutPixelFormat.Pbgra32);
        return (Of(over), Of(multiplied), Of(differenced));
    }

    private static void Put(byte[] into, int pixel, byte blue, byte green, byte red, byte alpha)
    {
        var at = pixel * 4;
        (into[at], into[at + 1], into[at + 2], into[at + 3]) = (blue, green, red, alpha);
    }
}
