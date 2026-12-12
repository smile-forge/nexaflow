using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// OpenDocument texts as a person has them: the sample document packed as a text and as a template — what the package is stored first, a
/// manifest naming its parts — and a document written flat, in one file. Each opens on a Writing page.
/// </summary>
internal sealed class OdtSamples : ISampleSet
{
    private static readonly DateTimeOffset Epoch = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string TextType = "application/vnd.oasis.opendocument.text";
    private const string TemplateType = "application/vnd.oasis.opendocument.text-template";

    public string SubDirectory => "odt";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Raw("report.odt", Packed(TextType)),
        SampleFile.Raw("report-template.ott", Packed(TemplateType)),
        SampleFile.Text("field-notes.fodt", Flat),
    ];

    /// <summary>The sample's styles and content packed as <paramref name="type"/>, as an office suite packs them.</summary>
    private static byte[] Packed(string type)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry(zip, "mimetype", type, CompressionLevel.NoCompression);
            Entry(zip, "META-INF/manifest.xml",
                  "<?xml version=\"1.0\" encoding=\"UTF-8\"?><manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\">"
                  + $"<manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"{type}\"/>"
                  + "<manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"/>"
                  + "<manifest:file-entry manifest:full-path=\"styles.xml\" manifest:media-type=\"text/xml\"/></manifest:manifest>",
                  CompressionLevel.Optimal);
            Entry(zip, "content.xml", OdtTexts.Content, CompressionLevel.Optimal);
            Entry(zip, "styles.xml", OdtTexts.Styles, CompressionLevel.Optimal);
        }

        return packed.ToArray();
    }

    private static void Entry(ZipArchive zip, string name, string said, CompressionLevel level)
    {
        var entry = zip.CreateEntry(name, level);
        entry.LastWriteTime = Epoch;

        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes(said));
    }

    /// <summary>A short document written flat: its styles and its text in the one <c>office:document</c>.</summary>
    private const string Flat =
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <office:document xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0" office:version="1.3" office:mimetype="application/vnd.oasis.opendocument.text"><office:styles><style:default-style style:family="paragraph"><style:text-properties fo:font-size="12pt"/></style:default-style><style:style style:name="Standard" style:family="paragraph"/><style:style style:name="Heading_20_1" style:display-name="Heading 1" style:family="paragraph" style:parent-style-name="Standard" style:default-outline-level="1"><style:text-properties fo:font-size="18pt" fo:font-weight="bold"/></style:style></office:styles><office:body><office:text><text:h text:style-name="Heading_20_1" text:outline-level="1">Field notes</text:h><text:p text:style-name="Standard">Written flat, styles and text in the one file.</text:p></office:text></office:body></office:document>
        """;
}
