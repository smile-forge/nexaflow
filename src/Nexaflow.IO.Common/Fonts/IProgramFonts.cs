namespace Nexaflow.IO.Common.Fonts;

/// <summary>
/// The font files programs keep for the signed-in user beyond the faces installed on the machine — Office's cloud fonts, fetched the
/// first time a document names one — which a document may name and the program that wrote it would draw it in.
/// </summary>
public interface IProgramFonts
{
    /// <summary>Every such file there is now, by its full path.</summary>
    IReadOnlyList<string> Files();
}
