using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Features.Writing;

/// <summary>
/// The pictures a package holds, by the path inside it a document names each by — every one at hand as the document is laid, as a page has them
/// once its pictures have arrived, so a sweep measures the page as it is shown rather than before its pictures came.
/// </summary>
internal sealed class PackagePictures : IContentPictures
{
    private readonly Dictionary<string, byte[]> _parts;

    private PackagePictures(Dictionary<string, byte[]> parts) => _parts = parts;

    public event EventHandler? Arrived { add { } remove { } }

    public static PackagePictures Of(byte[] package)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        var parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || entry.FullName.EndsWith('/') || entry.Length > 64L << 20) continue;

            using var read = entry.Open();
            using var bytes = new MemoryStream();
            read.CopyTo(bytes);
            parts[entry.FullName] = bytes.ToArray();
        }

        return new PackagePictures(parts);
    }

    public byte[]? Named(string named) => _parts.GetValueOrDefault(named.StartsWith("./", StringComparison.Ordinal) ? named[2..] : named);
}
