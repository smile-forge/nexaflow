using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Nexaflow.Media.Pictures.Metadata;

/// <summary>
/// The properties one namespace holds in an XMP packet: read as each property's values, and written back into a packet
/// with every other namespace's properties kept as they were. A property is a simple value or an ordered list
/// (<c>rdf:Seq</c>).
/// </summary>
public static class XmpProperties
{
    private static readonly XNamespace Meta = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>
    /// The properties of <paramref name="ns"/> in <paramref name="packet"/>, by name: a simple value as one value, a list's
    /// values in order. Empty where the packet holds none, is null, or does not read as XMP.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Read(byte[]? packet, string ns)
    {
        var found = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (Parse(packet) is not { } document) return found;
        XNamespace space = ns;
        foreach (var description in document.Descendants(Rdf + "Description"))
        {
            foreach (var attribute in description.Attributes().Where(a => a.Name.Namespace == space))
                found[attribute.Name.LocalName] = [attribute.Value];
            foreach (var element in description.Elements().Where(e => e.Name.Namespace == space))
                found[element.Name.LocalName] = Values(element);
        }
        return found;
    }

    /// <summary>
    /// <paramref name="packet"/> — or a new one where it is null or does not read as XMP — with <paramref name="ns"/>'s
    /// properties replaced by <paramref name="properties"/>, in a description of their own under <paramref name="prefix"/>.
    /// A property named in <paramref name="lists"/>, or with other than one value, is written as a list.
    /// </summary>
    public static byte[] Written(byte[]? packet, string ns, string prefix, IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> properties,
                                 IReadOnlySet<string> lists)
    {
        var document = Parse(packet) ?? Fresh();
        XNamespace space = ns;
        var rdf = document.Descendants(Rdf + "RDF").First();
        foreach (var description in rdf.Elements(Rdf + "Description").ToList())
        {
            description.Attributes().Where(a => a.Name.Namespace == space).Remove();
            description.Elements().Where(e => e.Name.Namespace == space).Remove();
            bool holdsMore = description.HasElements
                          || description.Attributes().Any(a => !a.IsNamespaceDeclaration && a.Name != Rdf + "about");
            if (!holdsMore) description.Remove();
        }

        var ours = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""), new XAttribute(XNamespace.Xmlns + prefix, ns));
        foreach (var (name, values) in properties)
        {
            ours.Add(lists.Contains(name) || values.Count != 1
                ? new XElement(space + name, new XElement(Rdf + "Seq", values.Select(value => new XElement(Rdf + "li", value))))
                : new XElement(space + name, values[0]));
        }
        rdf.Add(ours);
        return Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
    }

    private static IReadOnlyList<string> Values(XElement element)
    {
        var list = element.Element(Rdf + "Seq") ?? element.Element(Rdf + "Bag") ?? element.Element(Rdf + "Alt");
        return list is null ? [element.Value] : [.. list.Elements(Rdf + "li").Select(li => li.Value)];
    }

    private static XDocument? Parse(byte[]? packet)
    {
        if (packet is not { Length: > 0 }) return null;
        try
        {
            var document = XDocument.Parse(Encoding.UTF8.GetString(packet).TrimStart('\uFEFF', '\0'), LoadOptions.PreserveWhitespace);
            return document.Descendants(Rdf + "RDF").Any() ? document : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>An empty packet, wrapped as XMP's own writers wrap one.</summary>
    private static XDocument Fresh() => new(
        new XProcessingInstruction("xpacket", "begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\""),
        new XElement(Meta + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", Meta.NamespaceName),
            new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName))),
        new XProcessingInstruction("xpacket", "end=\"w\""));
}
