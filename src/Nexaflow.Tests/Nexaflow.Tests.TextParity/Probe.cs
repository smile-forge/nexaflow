using Nexaflow.Markdown.Layout;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// One run of words set by both media, every measure of it written out side by side — what the <c>probe</c> verb prints, to read how
/// the two set a run that a laid tree shows them setting differently.
/// </summary>
internal static class Probe
{
    public static async Task Run(WpfSide wpf, AvaloniaSide avalonia, string text, string family, double size, double room, LayoutAlign align, int weight, string? font)
    {


        foreach (var side in new Side[] { wpf, avalonia })
            Console.WriteLine(await side.RunAsync(() => font is null ? Measured(side.Laying, text, family, size, room, align, weight) : Characters(side.Laying, font, text, size)));
    }

    private static string Measured(ILayoutMedium medium, string text, string family, double size, double room, LayoutAlign align, int weight)
    {
        var set = medium.Shape(text, medium.Face(family, weight), size, medium.Ink(LayoutColor.Of(0, 0, 0)));
        if (double.IsFinite(room) || align != LayoutAlign.Left) set.Bound(room, align);

        var tops = new SortedSet<double>();
        for (var at = 0; at < text.Length; at++)
            if (set.LetterAt(at) is { IsEmpty: false } letter) tops.Add(Math.Round(letter.Top, 2));

        var letters = string.Join(" ", Enumerable.Range(0, Math.Min(text.Length, 12)).Select(at => set.LetterAt(at)).Select(box => box.IsEmpty ? "∅" : $"{box.X:0.##}+{box.Width:0.##}@{box.Y:0.##}"));

        return $"{medium.GetType().Name,-16} W {set.Width:0.###} WS {set.WidthWithSpace:0.###} H {set.Height:0.###} B {set.Baseline:0.###} E {set.Extent:0.###} O {set.Overhang:0.###} cut {set.CutShort} lines {tops.Count}\n" +
               $"{"",-16} letters {letters}\n" +
               $"{"",-16} covers {Boxed(set.Covers(default, 0, text.Length))}  measured {Measuring(medium, family, weight, size, text)}";
    }

    /// <summary>Each character of <paramref name="text"/> set alone in the face shipped as <paramref name="file"/>, as a typesetter sets it, and how far its ink reaches.</summary>
    private static string Characters(ILayoutMedium medium, string file, string text, double size)
    {
        var face = medium.Font(file);
        var boxes = text.Select(character => medium.Character(face, character, size, default) is { } glyphs
            ? $"{character} {glyphs.Covers.X:0.###},{glyphs.Covers.Y:0.###} {glyphs.Covers.Width:0.###}×{glyphs.Covers.Height:0.###} letter {Lettered(medium.Letter(face, character))}"
            : $"{character} ∅");

        return $"{medium.GetType().Name,-16} {string.Join("  ", boxes)}";
    }

    private static string Lettered(LetterInk ink) => $"{ink.Width:0.####}/{ink.Height:0.####}/{ink.Depth:0.####}";

    private static string Boxed(LayoutRect box) => box.IsEmpty ? "∅" : $"{box.X:0.###},{box.Y:0.###} {box.Width:0.###}×{box.Height:0.###}";

    private static string Measuring(ILayoutMedium medium, string family, int weight, double size, string text)
    {
        var (width, advance) = medium.Measuring(medium.Face(family, weight), size).Of(text);
        return $"{width:0.###} / {advance:0.###}";
    }
}
