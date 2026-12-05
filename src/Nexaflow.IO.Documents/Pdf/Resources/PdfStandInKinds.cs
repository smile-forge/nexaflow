using System.Text.RegularExpressions;
using UglyToad.PdfPig.PdfFonts;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>The kind of installed face that stands in for a font a document names without carrying it.</summary>
internal enum PdfStandInKind
{
    Sans,
    Serif,
    Fixed,
}

/// <summary>
/// What kind of face a font asks for: fixed pitch or serif by its descriptor's flags (9.8.2), or by its name where it has no
/// descriptor or its flags say neither — so a font a document names but neither carries nor finds installed is drawn in an
/// installed face of its own kind rather than a sans for everything — and the installed families that stand in for each kind.
/// </summary>
internal static partial class PdfStandInKinds
{
    /// <summary>Installed families that stand in, in turn, for a sans-serif font: Latin, then symbols, then CJK.</summary>
    private static readonly string[] SansFamilies =
        ["Arial", "Segoe UI", "Segoe UI Symbol", "Yu Gothic", "MS Gothic", "Microsoft YaHei", "Malgun Gothic", "Nirmala UI"];

    /// <summary>Installed families that stand in, in turn, for a serif font.</summary>
    private static readonly string[] SerifFamilies =
        ["Times New Roman", "Segoe UI", "Segoe UI Symbol", "Yu Mincho", "MS Mincho", "SimSun", "Batang", "Nirmala UI"];

    /// <summary>Installed families that stand in, in turn, for a fixed-pitch font.</summary>
    private static readonly string[] FixedFamilies =
        ["Courier New", "Consolas", "Segoe UI Symbol", "MS Gothic", "SimSun", "Nirmala UI"];

    /// <summary>The kind a font of these descriptor <paramref name="flags"/> — null where it has none — and this
    /// <paramref name="name"/> asks for; either saying fixed pitch or serif is enough.</summary>
    public static PdfStandInKind Of(FontDescriptorFlags? flags, string? name)
    {
        name ??= string.Empty;
        if (flags?.HasFlag(FontDescriptorFlags.FixedPitch) == true || FixedName().IsMatch(name)) return PdfStandInKind.Fixed;
        if (flags?.HasFlag(FontDescriptorFlags.Serif) == true || SerifName().IsMatch(name)) return PdfStandInKind.Serif;
        return PdfStandInKind.Sans;
    }

    /// <summary>
    /// The installed families that stand in, in turn, for a font of <paramref name="kind"/> whose own is not installed, covering the
    /// scripts a document most often names a font for without embedding it — Latin, symbols, CJK — so a letter missing from one
    /// is found in the next.
    /// </summary>
    public static IReadOnlyList<string> Families(PdfStandInKind kind) => kind switch
    {
        PdfStandInKind.Serif => SerifFamilies,
        PdfStandInKind.Fixed => FixedFamilies,
        _ => SansFamilies,
    };

    /// <summary>A font name that says serif — Latin or CJK: Times, Roman, Mincho, Song, Ming, Batang.</summary>
    [GeneratedRegex("(?i)serif|times|roman|garamond|georgia|minion|mincho|song|ming|batang|myeongjo")]
    private static partial Regex SerifName();

    /// <summary>A font name that says fixed pitch: Courier, a monospace, a typewriter face.</summary>
    [GeneratedRegex("(?i)courier|mono|consol|typewriter|fixed")]
    private static partial Regex FixedName();
}
