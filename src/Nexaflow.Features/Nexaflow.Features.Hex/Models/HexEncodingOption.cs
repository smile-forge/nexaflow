using Nexaflow.Localization;

namespace Nexaflow.Features.Hex.Models;

/// <summary>
/// One choice the encoding selector offers: the encoding, and what it is called. Every <see cref="HexEncoding"/> is offered, so whatever
/// the decoded pane is reading with — however it was chosen, by a person or by the assistant — the selector can say so.
/// </summary>
public sealed record HexEncodingOption(HexEncoding Encoding, string Label)
{
    /// <summary>The choices, in the order the selector lists them.</summary>
    public static IReadOnlyList<HexEncodingOption> All { get; } =
    [
        new(HexEncoding.Auto,    Str.Get("Hex.Toolbar.EncodingAuto")),
        new(HexEncoding.Ascii,   NameOf(HexEncoding.Ascii)),
        new(HexEncoding.Utf8,    NameOf(HexEncoding.Utf8)),
        new(HexEncoding.Utf16LE, NameOf(HexEncoding.Utf16LE)),
        new(HexEncoding.Utf16BE, NameOf(HexEncoding.Utf16BE)),
    ];

    /// <summary>The choice for <paramref name="encoding"/>.</summary>
    public static HexEncodingOption For(HexEncoding encoding) => All.First(o => o.Encoding == encoding);

    /// <summary>What an encoding is called where it is named on its own — the status bar's word for what Auto settled on. Encoding names
    /// are the same in every language.</summary>
    public static string NameOf(HexEncoding encoding) => encoding switch
    {
        HexEncoding.Ascii   => "ASCII",
        HexEncoding.Utf8    => "UTF-8",
        HexEncoding.Utf16LE => "UTF-16 LE",
        HexEncoding.Utf16BE => "UTF-16 BE",
        _                   => Str.Get("Hex.Toolbar.EncodingAuto"),
    };

    /// <summary>What a selector that draws its items as text shows.</summary>
    public override string ToString() => Label;
}
