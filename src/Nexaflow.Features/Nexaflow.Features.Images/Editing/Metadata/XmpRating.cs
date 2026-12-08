using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Nexaflow.Features.Images.Model;

namespace Nexaflow.Features.Images.Editing.Metadata;

/// <summary>
/// A picture's rating as its XMP packet keeps it, where File Explorer, Lightroom and Bridge read and write it: <c>xmp:Rating</c>,
/// 1 to 5 stars, −1 rejected, absent unrated; and Windows' own copy beside it, <c>MicrosoftPhoto:Rating</c>, a percentage. It is
/// read from the stars first, then Windows' copy; written to both, so every reader agrees. Whatever else the packet says — a
/// title, keywords, the camera's settings — is left as it was.
/// </summary>
public static class XmpRating
{
    private static readonly XNamespace Meta = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace MicrosoftPhoto = "http://ns.microsoft.com/photo/1.0/";

    /// <summary>Room left in a packet written here, so the next tool to change it can do so in place, as the XMP standard asks.</summary>
    private const int Padding = 2048;

    /// <summary>The rating <paramref name="packet"/> holds; unrated where it holds none, or is no packet at all.</summary>
    public static PictureRating Read(ReadOnlySpan<byte> packet)
    {
        if (Parse(packet) is not { } root) return PictureRating.None;
        var descriptions = root.Descendants(Rdf + "Description").ToList();

        foreach (var description in descriptions)
            if (Value(description, Xmp + "Rating") is { } stars && double.TryParse(stars, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                return PictureRating.FromStars((int)Math.Round(number));

        foreach (var description in descriptions)
            if (Value(description, MicrosoftPhoto + "Rating") is { } percent && int.TryParse(percent, NumberStyles.Integer, CultureInfo.InvariantCulture, out var share))
                return PictureRating.FromPercent(share);

        return PictureRating.None;
    }

    /// <summary>
    /// <paramref name="packet"/> — or a new one, where there is none — saying <paramref name="rating"/>, and the rest of it as it was.
    /// Unrated takes the rating out.
    /// </summary>
    public static byte[] With(ReadOnlySpan<byte> packet, PictureRating rating)
    {
        var root = Parse(packet) is { } parsed && parsed.Descendants(Rdf + "RDF").Any() ? parsed : NewRoot();
        var rdf = root.Descendants(Rdf + "RDF").First();

        foreach (var description in rdf.Elements(Rdf + "Description"))
        {
            description.Attribute(Xmp + "Rating")?.Remove();
            description.Attribute(MicrosoftPhoto + "Rating")?.Remove();
            description.Elements(Xmp + "Rating").Remove();
            description.Elements(MicrosoftPhoto + "Rating").Remove();
        }

        if (rating != PictureRating.None)
        {
            var target = rdf.Elements(Rdf + "Description").FirstOrDefault();
            if (target is null)
            {
                target = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""));
                rdf.Add(target);
            }
            Declare(target, "xmp", Xmp);
            target.SetAttributeValue(Xmp + "Rating", rating.Stars.ToString(CultureInfo.InvariantCulture));
            if (rating.Percent is { } percent)
            {
                Declare(target, "MicrosoftPhoto", MicrosoftPhoto);
                target.SetAttributeValue(MicrosoftPhoto + "Rating", percent.ToString(CultureInfo.InvariantCulture));
            }
        }

        var text = new StringBuilder();
        text.Append("<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n");
        text.Append(root.ToString(SaveOptions.DisableFormatting));
        text.Append('\n').Append(' ', Padding).Append("\n<?xpacket end=\"w\"?>");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>The packet's root — <c>x:xmpmeta</c>, or a bare <c>rdf:RDF</c> — or null where it is not XML. No DTD is read.</summary>
    private static XElement? Parse(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty) return null;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = false };
            using var reader = XmlReader.Create(new StringReader(Encoding.UTF8.GetString(packet).TrimEnd('\0')), settings);
            return XDocument.Load(reader).Root;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static XElement NewRoot() =>
        new(Meta + "xmpmeta",
            new XAttribute(XNamespace.Xmlns + "x", Meta),
            new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf)));

    /// <summary>A property written as an attribute, or as an element of its own: both are XMP.</summary>
    private static string? Value(XElement description, XName name) =>
        description.Attribute(name)?.Value ?? description.Element(name)?.Value;

    /// <summary>The prefix the property is written with, declared where it is used unless it already is.</summary>
    private static void Declare(XElement element, string prefix, XNamespace space)
    {
        if (element.GetPrefixOfNamespace(space) is null) element.SetAttributeValue(XNamespace.Xmlns + prefix, space.NamespaceName);
    }
}
