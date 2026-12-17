namespace Nexaflow.Fonts;

/// <summary>A glyph's advance, as a face's horizontal metrics (<c>hmtx</c>) give it.</summary>
public static class HmtxFields
{
    /// <summary>
    /// How far <paramref name="glyph"/> moves what follows it, in design units: its own entry among the first <paramref name="metricCount"/>
    /// (<see cref="HheaFields.MetricCount"/>), else the last of them; nought where the table says nothing.
    /// </summary>
    public static int Advance(ReadOnlySpan<byte> hmtx, int metricCount, ushort glyph) =>
        metricCount == 0 ? 0 : SfntBytes.U16OrZero(hmtx, 4 * Math.Min((int)glyph, metricCount - 1));
}
