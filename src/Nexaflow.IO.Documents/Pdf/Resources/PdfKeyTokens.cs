using System.Text;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// A value as the document's text writes it — <c>6 0 R</c>, <c>[/Indexed /DeviceRGB 1 &lt;FF0000&gt;]</c>, <c>&lt;&lt; /W 4 … &gt;&gt;</c> —
/// read back into the token PdfPig holds it as. The text is PDF's own syntax, its bytes one to a character
/// (<see cref="PdfAsText"/>), so PdfPig's scanner reads it as it reads the file; a reference names the object of that number in
/// the document it was written from.
/// </summary>
internal static class PdfKeyTokens
{
    /// <summary>How deep arrays and dictionaries may nest in one value.</summary>
    private const int Depth = 64;

    /// <summary>The value <paramref name="written"/> spells, or null where it spells none, or more than one.</summary>
    public static IToken? Read(string written)
    {
        try
        {
            // Read as the one item of an array, so a reference's three words are read as the reference they make.
            var scanner = new CoreTokenScanner(new MemoryInputBytes(Encoding.Latin1.GetBytes($"[{written}]")), new StackDepthGuard(Depth));
            return scanner.TryReadToken(out ArrayToken read) && read is { Data.Count: 1 } ? read.Data[0] : null;
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            return null;
        }
    }
}
