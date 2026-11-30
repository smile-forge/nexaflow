using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Tests.EngineContract;

/// <summary>What content is drawn in on the headless medium: plain colours as its inks, and its faces by name.</summary>
internal static class HeadlessStyle
{
    public static LayoutStyle Of(ILayoutMedium medium)
    {
        LayoutInk Ink(byte r, byte g, byte b) => medium.Ink(LayoutColor.Of(r, g, b));

        var text = Ink(0x1F, 0x1F, 0x23);
        var muted = Ink(0x5C, 0x5F, 0x66);
        var accent = Ink(0x18, 0x57, 0xC0);
        var ground = Ink(0xF4, 0xF4, 0xF6);

        return new LayoutStyle((family, weight, italic) => medium.Face(family, weight, italic))
        {
            Text = text,
            TextMuted = muted,
            Accent = accent,
            Heading = accent,
            DefTerm = text,
            Citation = accent,
            Marked = Ink(0xFF, 0xE0, 0x60),
            Success = Ink(0x1E, 0x7E, 0x4A),
            Warning = Ink(0xB4, 0x6A, 0x00),
            Danger = Ink(0xC0, 0x2A, 0x2A),
            Important = accent,
            CodeBg = ground,
            CodeBorder = muted,
            QuoteBg = ground,
            Hr = muted,
            TableBorder = muted,
            TableHeaderBg = ground,
            TableAltRowBg = ground,
            FigureBg = ground,
            FigureBorder = muted,
            FooterBg = ground,
            QrDark = text,
            QrLight = Ink(0xFF, 0xFF, 0xFF),
            BarcodeDark = text,
            BarcodeLight = Ink(0xFF, 0xFF, 0xFF),
            Series = [accent, Ink(0xC0, 0x2A, 0x2A), Ink(0x1E, 0x7E, 0x4A)],
            Elements = new Dictionary<string, LayoutInk>(),
            Swatches = static () => [],
            TextFont = "Text",
            MonoFont = "Mono",
            IconFace = medium.Face("Icons"),
            Says = static key => key,
        };
    }
}
