using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Xml.Linq;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Printing;

/// <summary>
/// One printer as Windows' Print Ticket service describes it, asked without any of the system's dialogs: the papers it prints on, and — for a
/// paper, a way up and a number of copies — the print ticket that asks for them, with the area of the sheet the printer can print on and how
/// finely it prints, both read back from the printer's own capabilities under that ticket.
///
/// <para>
/// <strong>Over the printer's own settings.</strong> What the reader does not choose stays as the printer is set: every ticket is the printer's
/// default ticket with the choices merged over it and checked by its driver, so a duplex or a tray set as its default is kept.
/// </para>
/// </summary>
internal sealed class PrinterTickets : IDisposable
{
    private static readonly XNamespace Framework = "http://schemas.microsoft.com/windows/2003/08/printing/printschemaframework";
    private static readonly XNamespace Keywords = "http://schemas.microsoft.com/windows/2003/08/printing/printschemakeywords";
    private static readonly XNamespace Instance = "http://www.w3.org/2001/XMLSchema-instance";
    private static readonly XNamespace Schema = "http://www.w3.org/2001/XMLSchema";

    /// <summary>A micron, in device-independent pixels: the Print Schema measures in microns, the layout in 96ths of an inch.</summary>
    private const double DipsPerMicron = 96 / 25400.0;

    private IntPtr _provider;
    private readonly byte[] _defaults;

    private PrinterTickets(string printer, IntPtr provider, byte[] defaults)
    {
        Printer = printer;
        _provider = provider;
        _defaults = defaults;
    }

    /// <summary>The printer described.</summary>
    public string Printer { get; }

    /// <summary>The printer's Print Ticket service opened, with its default ticket read from its driver's default settings.</summary>
    public static PrinterTickets Open(string printer)
    {
        Check(Native.PTOpenProvider(printer, 1, out var provider));

        try
        {
            var (mode, size) = InstalledPrinters.DefaultMode(printer);
            try
            {
                var ticket = Streams.Empty();
                Check(Native.PTConvertDevModeToPrintTicket(provider, (uint)size, mode, Native.JobScope, ticket));
                return new PrinterTickets(printer, provider, Streams.Read(ticket));
            }
            finally
            {
                Marshal.FreeHGlobal(mode);
            }
        }
        catch
        {
            Native.PTCloseProvider(provider);
            throw;
        }
    }

    /// <summary>The papers the printer prints on, as its driver names them, the one it is set to first.</summary>
    public IReadOnlyList<PrintPaper> Papers()
    {
        var capabilities = Capabilities(_defaults);
        var current = Chosen(XDocument.Parse(Encoding.UTF8.GetString(_defaults)), "PageMediaSize");

        var papers = new List<PrintPaper>();
        if (Feature(capabilities, "PageMediaSize") is not { } sizes) return papers;

        foreach (var option in sizes.Elements(Framework + "Option"))
        {
            if (Named(option) is not { } name) continue;

            var width = Scored(option, "MediaSizeWidth");
            var height = Scored(option, "MediaSizeHeight");
            if (width is not > 0 || height is not > 0) continue;

            var shown = option.Elements(Framework + "Property").FirstOrDefault(property => Is(property, Keywords + "DisplayName"))
                              ?.Element(Framework + "Value")?.Value ?? name.LocalName;

            papers.Add(new PrintPaper(name, shown, new LayoutSize(width.Value * DipsPerMicron, height.Value * DipsPerMicron)));
        }

        return [.. papers.OrderBy(paper => paper.Name == current ? 0 : 1)];
    }

    /// <summary>
    /// The ticket that prints on <paramref name="paper"/>, turned as <paramref name="landscape"/> says, <paramref name="copies"/> times — merged
    /// over the printer's defaults and checked by its driver — with the sheet the printer then prints on.
    /// </summary>
    public PrintTicketed Ticket(PrintPaper paper, bool landscape, int copies)
    {
        var delta = new XDocument(
            new XElement(Framework + "PrintTicket",
                new XAttribute(XNamespace.Xmlns + "psf", Framework.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "psk", Keywords.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "xsi", Instance.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "xsd", Schema.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "n0", paper.Name.NamespaceName),
                new XAttribute("version", 1),
                Choice("PageMediaSize", paper.Name),
                Choice("PageOrientation", Keywords + (landscape ? "Landscape" : "Portrait")),
                new XElement(Framework + "ParameterInit", new XAttribute("name", "psk:JobCopiesAllDocuments"),
                    new XElement(Framework + "Value", new XAttribute(Instance + "type", "xsd:integer"), Math.Max(1, copies)))));

        var merged = Streams.Empty();
        var error = IntPtr.Zero;
        try
        {
            Check(Native.PTMergeAndValidatePrintTicket(_provider, Streams.Of(_defaults), Streams.Of(Encoding.UTF8.GetBytes(delta.ToString(SaveOptions.DisableFormatting))),
                                                       Native.JobScope, merged, out error));
        }
        finally
        {
            if (error != IntPtr.Zero) Marshal.FreeBSTR(error);
        }

        var ticket = Streams.Read(merged);
        var capabilities = Capabilities(ticket);

        return new PrintTicketed(ticket, Sheet(capabilities, paper, landscape), Resolution(XDocument.Parse(Encoding.UTF8.GetString(ticket)), capabilities));
    }

    /// <summary>
    /// Where the printer prints on a sheet under the ticket whose capabilities these are: its imageable area, in device-independent pixels, the
    /// page turned as the ticket turns it — the paper's whole where the printer does not say.
    /// </summary>
    private static PrintedPage Sheet(XDocument capabilities, PrintPaper paper, bool landscape)
    {
        var media = paper.Size;
        var area = new LayoutRect(0, 0, media.Width, media.Height);

        if (Property(capabilities, "PageImageableSize")?.Elements(Framework + "Property").FirstOrDefault(p => Is(p, Keywords + "ImageableArea")) is { } imageable)
        {
            double Of(string name) => Number(imageable.Elements(Framework + "Property").FirstOrDefault(p => Is(p, Keywords + name))) ?? 0;

            var (x, y, wide, tall) = (Of("OriginWidth") * DipsPerMicron, Of("OriginHeight") * DipsPerMicron, Of("ExtentWidth") * DipsPerMicron, Of("ExtentHeight") * DipsPerMicron);
            if (wide > 0 && tall > 0) area = new LayoutRect(x, y, wide, tall);
        }

        if (!landscape) return new PrintedPage(media, area);

        // The Print Schema says the imageable area on the paper as it is fed; turned a quarter to lie landscape, what was its foot is its left.
        var turned = new LayoutSize(media.Height, media.Width);
        return new PrintedPage(turned, new LayoutRect(area.Top, media.Width - area.Right, area.Height, area.Width));
    }

    /// <summary>How many dots an inch the ticket prints at, across — six hundred where neither it nor the printer says.</summary>
    private static double Resolution(XDocument ticket, XDocument capabilities)
    {
        if (Feature(ticket, "PageResolution")?.Element(Framework + "Option") is { } chosen && Scored(chosen, "ResolutionX") is { } across && across > 0) return across;

        return Feature(capabilities, "PageResolution")?.Elements(Framework + "Option").Select(option => Scored(option, "ResolutionX")).FirstOrDefault(dpi => dpi > 0) ?? 600;
    }

    private XDocument Capabilities(byte[] ticket)
    {
        var capabilities = Streams.Empty();
        var error = IntPtr.Zero;
        try
        {
            Check(Native.PTGetPrintCapabilities(_provider, Streams.Of(ticket), capabilities, out error));
        }
        finally
        {
            if (error != IntPtr.Zero) Marshal.FreeBSTR(error);
        }

        return XDocument.Parse(Encoding.UTF8.GetString(Streams.Read(capabilities)));
    }

    private static XElement Choice(string feature, XName option) =>
        new(Framework + "Feature", new XAttribute("name", "psk:" + feature),
            new XElement(Framework + "Option", new XAttribute("name", Qualified(option))));

    /// <summary>A name as the ticket writes it: the keywords' prefix for a keyword, the paper's own namespace's prefix for a paper its driver names.</summary>
    private static string Qualified(XName name) => name.Namespace == Keywords ? "psk:" + name.LocalName : "n0:" + name.LocalName;

    private static XElement? Feature(XDocument document, string name) =>
        document.Root?.Elements(Framework + "Feature").FirstOrDefault(feature => Is(feature, Keywords + name));

    private static XElement? Property(XDocument document, string name) =>
        document.Root?.Elements(Framework + "Property").FirstOrDefault(property => Is(property, Keywords + name));

    /// <summary>The option the ticket chooses for <paramref name="feature"/>, by its full name.</summary>
    private static XName? Chosen(XDocument ticket, string feature) => Feature(ticket, feature)?.Element(Framework + "Option") is { } option ? Named(option) : null;

    private static double? Scored(XElement option, string name) =>
        Number(option.Elements(Framework + "ScoredProperty").FirstOrDefault(property => Is(property, Keywords + name)));

    private static double? Number(XElement? property) =>
        property?.Element(Framework + "Value")?.Value is { } value && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>The full name an element's <c>name</c> attribute gives, its prefix resolved where it is written.</summary>
    private static XName? Named(XElement element)
    {
        if (element.Attribute("name")?.Value is not { } written) return null;

        var colon = written.IndexOf(':');
        if (colon < 0) return element.GetDefaultNamespace() + written;

        return element.GetNamespaceOfPrefix(written[..colon]) is { } space ? space + written[(colon + 1)..] : null;
    }

    private static bool Is(XElement element, XName name) => Named(element) == name;

    public void Dispose()
    {
        if (_provider == IntPtr.Zero) return;

        Native.PTCloseProvider(_provider);
        _provider = IntPtr.Zero;
    }

    private static void Check(int result)
    {
        if (result < 0) Marshal.ThrowExceptionForHR(result);
    }

    /// <summary>COM streams over memory, for the Print Ticket service, which reads and writes nothing else.</summary>
    private static class Streams
    {
        public static IStream Empty()
        {
            Check(Native.CreateStreamOnHGlobal(IntPtr.Zero, true, out var stream));
            return stream;
        }

        public static IStream Of(byte[] bytes)
        {
            var stream = Empty();
            stream.Write(bytes, bytes.Length, IntPtr.Zero);
            stream.Seek(0, 0, IntPtr.Zero);
            return stream;
        }

        public static byte[] Read(IStream stream)
        {
            stream.Stat(out var stat, 1);
            stream.Seek(0, 0, IntPtr.Zero);

            var bytes = new byte[stat.cbSize];
            var read = Marshal.AllocHGlobal(sizeof(int));
            try
            {
                stream.Read(bytes, bytes.Length, read);
                return bytes.AsSpan(0, Marshal.ReadInt32(read)).ToArray();
            }
            finally
            {
                Marshal.FreeHGlobal(read);
            }
        }
    }

    private static class Native
    {
        /// <summary><c>kPTJobScope</c>: a ticket for the whole job, its documents and its pages.</summary>
        public const int JobScope = 2;

        [DllImport("prntvpt.dll", CharSet = CharSet.Unicode)]
        public static extern int PTOpenProvider(string printer, uint version, out IntPtr provider);

        [DllImport("prntvpt.dll")]
        public static extern int PTCloseProvider(IntPtr provider);

        [DllImport("prntvpt.dll")]
        public static extern int PTConvertDevModeToPrintTicket(IntPtr provider, uint size, IntPtr mode, int scope, IStream ticket);

        [DllImport("prntvpt.dll")]
        public static extern int PTGetPrintCapabilities(IntPtr provider, IStream? ticket, IStream capabilities, out IntPtr error);

        [DllImport("prntvpt.dll")]
        public static extern int PTMergeAndValidatePrintTicket(IntPtr provider, IStream baseTicket, IStream delta, int scope, IStream result, out IntPtr error);

        [DllImport("ole32.dll")]
        public static extern int CreateStreamOnHGlobal(IntPtr memory, bool deleteOnRelease, out IStream stream);
    }
}

/// <summary>A paper a printer prints on: the Print Schema's name for it, what its driver calls it, and how large it is in device-independent pixels.</summary>
internal sealed record PrintPaper(XName Name, string Shown, LayoutSize Size)
{
    public override string ToString() => Shown;
}

/// <summary>A page as the printer prints it: the whole sheet, and the area on it the printer can print on, both in device-independent pixels.</summary>
internal sealed record PrintedPage(LayoutSize Sheet, LayoutRect Printable);

/// <summary>A print ticket checked by the printer's driver, the page it prints, and how many dots an inch it prints at.</summary>
internal sealed record PrintTicketed(byte[] Ticket, PrintedPage Page, double Dpi);
