using System.Globalization;
using Avalonia.Automation.Peers;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// Text attribute values between the forms the text contract speaks (<see cref="TextRangeAttribute"/>) and the forms UI
/// Automation reads: a colour as a COLORREF, a culture as its LCID, an enumeration as its number, peers as elements, a range as
/// a range node, and "not said" as UI Automation's reserved value.
/// </summary>
internal static class TextAttributeConversions
{
    /// <summary><paramref name="value"/>, as a range of <paramref name="owner"/> answered it, in the form UI Automation reads.</summary>
    public static object ToUia(PeerNode owner, object? value) => value switch
    {
        null => TextAttributeValue.NotSupported,
        TextAttributeValue reserved => reserved,
        bool or int or double or string or int[] or double[] => value,
        Color colour => ColorReference(colour),
        CultureInfo culture => culture.LCID,
        Enum named => Convert.ToInt32(named),
        AutomationPeer peer => owner.Window.NodeFor(peer),
        IReadOnlyList<AutomationPeer> peers => owner.Nodes(peers),
        ITextPatternRange range => new TextRangeNode(owner, range),
        _ => throw new NotSupportedException($"A text attribute valued as a {value.GetType().Name} has no form UI Automation reads."),
    };

    /// <summary>A value UI Automation searches <paramref name="attribute"/> for, in the form the text contract speaks.</summary>
    public static object? FromUia(TextRangeAttribute attribute, object? value) => (attribute, value) switch
    {
        (TextRangeAttribute.BackgroundColor or TextRangeAttribute.ForegroundColor or TextRangeAttribute.OverlineColor
            or TextRangeAttribute.StrikethroughColor or TextRangeAttribute.UnderlineColor, int reference) => Colour(reference),
        (TextRangeAttribute.Culture, int lcid) => CultureInfo.GetCultureInfo(lcid),
        (_, ElementNode element) => element.Peer,
        (_, object[] elements) when elements.All(element => element is ElementNode) => elements.Select(element => ((ElementNode)element).Peer).ToArray(),
        (_, TextRangeNode range) => range.Range,
        _ => value,
    };

    /// <summary>A colour as Win32's COLORREF: red in the low byte, then green, then blue.</summary>
    private static int ColorReference(Color colour) => colour.R | colour.G << 8 | colour.B << 16;

    private static Color Colour(int reference) => Color.FromRgb((byte)reference, (byte)(reference >> 8), (byte)(reference >> 16));
}
