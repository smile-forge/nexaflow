using UglyToad.PdfPig.Functions;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// A transfer function — a soft mask's <c>/TR</c> (11.6.5.2) — as the 256 levels a mask is read in: what each level the mask's group
/// gives, its luminosity or its alpha, becomes before it masks. A document inverts a gradient with one, <c>{1 exch sub}</c>, so that
/// the same fade can show one picture in and another out.
/// </summary>
internal static class PdfTransferLevels
{
    /// <summary>What <paramref name="function"/> makes of each level; a level it gives nothing for, or no number, stays as it was.</summary>
    public static byte[] Of(PdfFunction function)
    {
        var levels = new byte[256];
        for (var i = 0; i < levels.Length; i++)
        {
            var input = i / 255.0;
            var output = function.Eval(input);
            var level = output.Length > 0 && !double.IsNaN(output[0]) ? Math.Clamp(output[0], 0, 1) : input;
            levels[i] = (byte)Math.Round(level * 255);
        }

        return levels;
    }
}
