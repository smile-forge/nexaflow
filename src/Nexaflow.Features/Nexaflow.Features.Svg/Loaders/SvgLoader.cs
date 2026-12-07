using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Xml;
using Nexaflow.Features.Svg.Models;
using SkiaSharp;
using Svg;
using Svg.Skia;

namespace Nexaflow.Features.Svg.Loaders;

/// <summary>
/// Makes an SVG (or gzipped <c>.svgz</c>) file's bytes into <see cref="SvgArtwork"/>: Svg.Skia parses the document and records it as a
/// Skia picture, off the UI thread. The caller reads the file — through the runtime's file system, so one in an archive or on a location
/// is read as one on disk is.
/// <para>
/// Security: the document is parsed from an XXE-hardened, stream-backed <see cref="XmlReader"/> (no DTD, no external entity resolution,
/// no base URI), drawn as a static image (scripts, animation and interaction are never run), and may reach nothing outside itself but a
/// <c>data:</c> URL — so an untrusted SVG cannot make the viewer read another file, fetch from the network or expand entities without
/// bound.
/// </para>
/// </summary>
public sealed class SvgLoader
{
    private static readonly HashSet<string> ShapeElements = new(StringComparer.Ordinal)
    {
        "path", "rect", "circle", "ellipse", "line", "polyline", "polygon", "text", "image", "use",
    };

    public SvgArtwork Load(byte[] content)
    {
        SvgDocument document;
        using (var reader = OpenSvg(content))
            document = SvgDocument.Open<SvgDocument>(reader);

        document.LoadOptions = new SvgDocumentLoadOptions
        {
            ProcessingMode    = SvgProcessingMode.SecureStatic,
            ExternalResources = SvgExternalResourcePolicy.SameDocumentAndDataOnly,
        };

        var (width, height, viewBox, count) = ProbeMetadata(content);
        var (picture, drawsSomething) = Record(document);
        return new SvgArtwork(picture, drawsSomething, width, height, viewBox, count);
    }

    /// <summary>
    /// The document recorded as a picture of its own. Svg.Skia's renderer owns the picture it records and frees it with itself; the
    /// artwork outlives the renderer, so the recording is drawn into one the artwork owns, and the renderer — with the document model
    /// it built — goes at once. Whether it draws anything is read from that model: a document with nothing in it still has an extent
    /// (its declared size, or a pixel where it declares none), but no drawing commands.
    /// </summary>
    private static (SKPicture Picture, bool DrawsSomething) Record(SvgDocument document)
    {
        using var svg = new SKSvg();
        svg.Settings.EnableJavaScript         = false;
        svg.Settings.EnableExternalJavaScript = false;
        // A picture the drawing links to outside itself is never read; a grey box marks where it would be, rather than nothing.
        svg.Settings.EnableBrokenImagePlaceholders = true;

        var recorded = svg.FromSvgDocument(document);
        var cull     = recorded?.CullRect ?? SKRect.Empty;

        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(cull);
        if (recorded is not null) canvas.DrawPicture(recorded);
        return (recorder.EndRecording(), svg.Model?.Commands is { Count: > 0 });
    }

    /// <summary>Opens the content as an XXE-hardened <see cref="XmlReader"/>, transparently gunzipping when the content is gzip (covers
    /// <c>.svgz</c> and gzip content mislabeled <c>.svg</c>).</summary>
    private static XmlReader OpenSvg(byte[] content)
    {
        Stream fs = new MemoryStream(content, writable: false);
        try
        {
            int b0 = fs.ReadByte(), b1 = fs.ReadByte();
            fs.Position = 0;
            Stream svg = (b0 == 0x1F && b1 == 0x8B) ? new GZipStream(fs, CompressionMode.Decompress) : fs;

            return XmlReader.Create(svg, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, // block external DTDs
                XmlResolver = null,                    // no external entity / DTD resolution → kills XXE
                MaxCharactersFromEntities = 1024,
                CloseInput = true,                     // disposing the reader closes the whole stream chain
            });
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    /// <summary>Lightweight streaming pass over the same (gzip-aware) content for the footer metadata: the root <c>&lt;svg&gt;</c>
    /// width/height/viewBox and a drawable-element count. Cosmetic — failures are swallowed.</summary>
    private static (string? Width, string? Height, string? ViewBox, int Count) ProbeMetadata(byte[] content)
    {
        string? width = null, height = null, viewBox = null;
        int count = 0;
        try
        {
            using var reader = OpenSvg(content);
            bool rootSeen = false;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                var name = reader.LocalName;
                if (!rootSeen && name == "svg")
                {
                    rootSeen = true;
                    width = reader.GetAttribute("width");
                    height = reader.GetAttribute("height");
                    viewBox = reader.GetAttribute("viewBox");
                }
                if (ShapeElements.Contains(name)) count++;
            }
        }
        catch { /* metadata is cosmetic */ }
        return (width, height, viewBox, count);
    }
}
