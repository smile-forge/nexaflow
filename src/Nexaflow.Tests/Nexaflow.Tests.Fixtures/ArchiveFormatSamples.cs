using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using K4os.Compression.LZ4.Streams;
using CompressionMode = SharpCompress.Compressors.CompressionMode;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.LZMA;
using ZstdSharp;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// One valid file of every archive and compressed-stream kind the file map opens beyond the base set in <c>archive/</c>: the
/// zip-based packages (each holding what its kind holds — a manifest, a descriptor), every single-stream compressor alone and over
/// a tar, and the two containers with no writer in .NET, 7z and RAR. Written in-process, so every machine's corpus is the same:
/// the compressors the app itself reads with where a library writes them (Brotli, bzip2, lzip, LZMA, LZ4, Zstandard), and by hand
/// where none does — xz as stored LZMA2 chunks, Unix compress as 9-bit LZW, 7z with the Copy coder and RAR 5 stored.
/// </summary>
internal sealed class ArchiveFormatSamples : ISampleSet
{
    private static readonly DateTimeOffset Epoch = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly (string Name, byte[] Content)[] Bundle =
    [
        ("readme.txt", Utf8("# Archive sample\nA text file inside the archive.\n")),
        ("data.json", Utf8("{ \"name\": \"sample\", \"values\": [1, 2, 3] }\n")),
    ];

    private static readonly byte[] Note = Utf8("A single compressed note.\n");

    public string SubDirectory => "archive-formats";

    public IReadOnlyList<SampleFile> Files { get; } = Build();

    private static IReadOnlyList<SampleFile> Build()
    {
        var tar = Tar(Bundle);
        return
        [
            // The zip-based packages, each with what makes it its kind.
            SampleFile.Raw("library.jar", Zip(("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nCreated-By: Nexaflow\r\n\r\n"), ("com/example/greeting.properties", "greeting=Hello\n"))),
            SampleFile.Raw("site.war", Zip(("WEB-INF/web.xml", "<?xml version=\"1.0\"?>\n<web-app xmlns=\"https://jakarta.ee/xml/ns/jakartaee\" version=\"6.0\"/>\n"), ("index.html", "<h1>Hello</h1>\n"))),
            SampleFile.Raw("suite.ear", Zip(("META-INF/application.xml", "<?xml version=\"1.0\"?>\n<application xmlns=\"https://jakarta.ee/xml/ns/jakartaee\" version=\"10\"><module><web><web-uri>site.war</web-uri><context-root>/</context-root></web></module></application>\n"))),
            SampleFile.Raw("app.apk", Zip(("AndroidManifest.xml", "<?xml version=\"1.0\"?>\n<manifest package=\"com.example.app\"/>\n"), ("res/values/strings.xml", "<resources><string name=\"app\">App</string></resources>\n"))),
            SampleFile.Raw("widgets.aar", Zip(("AndroidManifest.xml", "<?xml version=\"1.0\"?>\n<manifest package=\"com.example.widgets\"/>\n"), ("R.txt", "int string app 0x7f010000\n"))),
            SampleFile.Raw("app.ipa", Zip(("Payload/App.app/Info.plist", "<?xml version=\"1.0\"?>\n<plist version=\"1.0\"><dict><key>CFBundleName</key><string>App</string></dict></plist>\n"))),
            SampleFile.Raw("places.kmz", Zip(("doc.kml", "<?xml version=\"1.0\"?>\n<kml xmlns=\"http://www.opengis.net/kml/2.2\"><Placemark><name>Here</name><Point><coordinates>0,51.5</coordinates></Point></Placemark></kml>\n"))),
            SampleFile.Raw("Sample.1.0.0.nupkg", Zip(("Sample.nuspec", "<?xml version=\"1.0\"?>\n<package><metadata><id>Sample</id><version>1.0.0</version><authors>Nexaflow</authors><description>A sample package.</description></metadata></package>\n"), ("[Content_Types].xml", "<?xml version=\"1.0\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"nuspec\" ContentType=\"application/octet\"/></Types>\n"))),
            SampleFile.Raw("extension.vsix", Zip(("extension.vsixmanifest", "<?xml version=\"1.0\"?>\n<PackageManifest Version=\"2.0.0\" xmlns=\"http://schemas.microsoft.com/developer/vsx-schema/2011\"><Metadata><Identity Id=\"Sample\" Version=\"1.0\" Language=\"en-US\" Publisher=\"Nexaflow\"/><DisplayName>Sample</DisplayName></Metadata></PackageManifest>\n"), ("[Content_Types].xml", "<?xml version=\"1.0\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"vsixmanifest\" ContentType=\"text/xml\"/></Types>\n"))),
            SampleFile.Raw("addon.xpi", Zip(("manifest.json", "{ \"manifest_version\": 2, \"name\": \"Sample\", \"version\": \"1.0\" }\n"))),
            SampleFile.Raw("sample-1.0-py3-none-any.whl", Zip(("sample/__init__.py", "__version__ = \"1.0\"\n"), ("sample-1.0.dist-info/METADATA", "Metadata-Version: 2.1\nName: sample\nVersion: 1.0\n"), ("sample-1.0.dist-info/WHEEL", "Wheel-Version: 1.0\nGenerator: nexaflow\nRoot-Is-Purelib: true\nTag: py3-none-any\n"), ("sample-1.0.dist-info/RECORD", "sample/__init__.py,,\nsample-1.0.dist-info/METADATA,,\nsample-1.0.dist-info/WHEEL,,\nsample-1.0.dist-info/RECORD,,\n"))),
            SampleFile.Raw("extension.crx", Crx3(Zip(("manifest.json", "{ \"manifest_version\": 3, \"name\": \"Sample\", \"version\": \"1.0\" }\n")))),

            // Every single-stream compressor, alone and over a tar.
            SampleFile.Raw("note.br", Brotli(Note)),
            SampleFile.Raw("bundle.tar.br", Brotli(tar)),
            SampleFile.Raw("note.bz2", Bzip2(Note)),
            SampleFile.Raw("bundle.tar.bz2", Bzip2(tar)),
            SampleFile.Raw("bundle.tbz2", Bzip2(tar)),
            SampleFile.Raw("bundle.tgz", Gzip(tar)),
            SampleFile.Raw("note.lz", Lzip(Note)),
            SampleFile.Raw("bundle.tar.lz", Lzip(tar)),
            SampleFile.Raw("note.lzma", LzmaAlone(Note)),
            SampleFile.Raw("bundle.tar.lzma", LzmaAlone(tar)),
            SampleFile.Raw("note.lz4", Lz4(Note)),
            SampleFile.Raw("bundle.tar.lz4", Lz4(tar)),
            SampleFile.Raw("note.zst", Zstd(Note)),
            SampleFile.Raw("bundle.tar.zst", Zstd(tar)),
            SampleFile.Raw("bundle.tzst", Zstd(tar)),
            SampleFile.Raw("note.xz", Xz(Note)),
            SampleFile.Raw("bundle.tar.xz", Xz(tar)),
            SampleFile.Raw("bundle.txz", Xz(tar)),
            SampleFile.Raw("note.Z", UnixCompress(Note)),
            SampleFile.Raw("bundle.tar.Z", UnixCompress(Tar([("readme.txt", Utf8("compressed\n"))]))),
            SampleFile.Raw("bundle.taz", UnixCompress(Tar([("readme.txt", Utf8("compressed\n"))]))),

            // The containers .NET has no writer for.
            SampleFile.Raw("bundle.7z", SevenZip(Bundle)),
            SampleFile.Raw("bundle.rar", Rar5(Bundle)),
        ];
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = Epoch;
                using var s = entry.Open();
                s.Write(Utf8(text));
            }
        return ms.ToArray();
    }

    private static byte[] Tar((string Name, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var writer = new TarWriter(ms, TarEntryFormat.Ustar, leaveOpen: true))
            foreach (var (name, content) in entries)
                writer.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, name) { ModificationTime = Epoch, DataStream = new MemoryStream(content) });
        return ms.ToArray();
    }

    private static byte[] Through(byte[] data, Func<Stream, Stream> compress)
    {
        using var ms = new MemoryStream();
        using (var z = compress(ms)) z.Write(data);
        return ms.ToArray();
    }

    private static byte[] Gzip(byte[] data) => Through(data, s => new GZipStream(s, CompressionLevel.Optimal, leaveOpen: true));

    private static byte[] Brotli(byte[] data) => Through(data, s => new BrotliStream(s, CompressionLevel.Optimal, leaveOpen: true));

    private static byte[] Bzip2(byte[] data) =>
        Through(data, s => BZip2Stream.Create(s, CompressionMode.Compress, decompressConcatenated: false, leaveOpen: true, tolerateTruncatedStream: false));

    private static byte[] Lzip(byte[] data) => Through(data, s => LZipStream.Create(s, CompressionMode.Compress, leaveOpen: true));

    private static byte[] Lz4(byte[] data) => Through(data, s => LZ4Stream.Encode(s, leaveOpen: true));

    private static byte[] Zstd(byte[] data) => Through(data, s => new CompressionStream(s));

    /// <summary>An .lzma as 7-Zip and xz write one: the coder's properties, the decoded length, then the stream.</summary>
    private static byte[] LzmaAlone(byte[] data)
    {
        using var packed = new MemoryStream();
        byte[] properties;
        using (var lz = LzmaStream.Create(new LzmaEncoderProperties(eos: false), isLzma2: false, packed))
        {
            lz.Write(data);
            properties = lz.Properties;
        }
        var length = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(length, data.Length);
        return [.. properties, .. length, .. packed.ToArray()];
    }

    /// <summary>
    /// An .xz stream of one block: an LZMA2 filter whose chunks are stored rather than packed (an LZMA2 stream may hold any chunk
    /// uncompressed), a CRC-32 check, the index naming the block, and the footer pointing back at it.
    /// </summary>
    private static byte[] Xz(byte[] data)
    {
        if (data.Length > 65536) throw new ArgumentException("one stored LZMA2 chunk holds 64 KiB", nameof(data));
        using var xz = new MemoryStream();

        byte[] flags = [0x00, 0x01];   // CRC-32 check
        xz.Write([0xFD, (byte)'7', (byte)'z', (byte)'X', (byte)'Z', 0x00]);
        xz.Write(flags);
        Le32(xz, Crc32(flags));

        // The block header: its size in fours less one, no sizes recorded, one filter — LZMA2 with a 4 KiB dictionary — padded to 8.
        byte[] header = [0x02, 0x00, 0x21, 0x01, 0x00, 0x00, 0x00, 0x00];
        xz.Write(header);
        Le32(xz, Crc32(header));

        // A stored chunk resetting the dictionary, its size less one big-endian, then the end of the LZMA2 stream.
        var chunk = new byte[3 + data.Length + 1];
        chunk[0] = 0x01;
        BinaryPrimitives.WriteUInt16BigEndian(chunk.AsSpan(1), (ushort)(data.Length - 1));
        data.CopyTo(chunk, 3);
        xz.Write(chunk);
        xz.Write(new byte[(4 - (chunk.Length % 4)) % 4]);
        Le32(xz, Crc32(data));

        using var index = new MemoryStream();
        index.WriteByte(0x00);
        Vli(index, 1);
        Vli(index, (ulong)(header.Length + 4 + chunk.Length + 4));   // unpadded: header, its CRC, the data, the check
        Vli(index, (ulong)data.Length);
        index.Write(new byte[(4 - (int)(index.Length % 4)) % 4]);
        var indexBytes = index.ToArray();
        xz.Write(indexBytes);
        Le32(xz, Crc32(indexBytes));

        var backward = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(backward, (uint)(((indexBytes.Length + 4) / 4) - 1));
        flags.CopyTo(backward, 4);
        Le32(xz, Crc32(backward));
        xz.Write(backward);
        xz.Write("YZ"u8);
        return xz.ToArray();

        static void Vli(Stream s, ulong v)
        {
            while (v >= 0x80)
            {
                s.WriteByte((byte)(v | 0x80));
                v >>= 7;
            }
            s.WriteByte((byte)v);
        }
    }

    /// <summary>
    /// Unix compress (.Z): the magic, block mode with 16-bit codes allowed, then LZW codes packed low bit first. Kept short enough that
    /// every code fits in nine bits, so the width never changes and no reader's padding rule is involved.
    /// </summary>
    private static byte[] UnixCompress(byte[] data)
    {
        var codes = new List<int>();
        var table = new Dictionary<(int, byte), int>();
        var next = 257;   // 256 is CLEAR in block mode
        var w = (int)data[0];
        for (var i = 1; i < data.Length; i++)
        {
            if (table.TryGetValue((w, data[i]), out var longer))
            {
                w = longer;
                continue;
            }
            codes.Add(w);
            table[(w, data[i])] = next++;
            w = data[i];
        }
        codes.Add(w);
        if (next > 511) throw new ArgumentException("the sample must keep to nine-bit codes", nameof(data));

        var bits = new List<byte> { 0x1F, 0x9D, 0x90 };
        int buffer = 0, held = 0;
        foreach (var code in codes)
        {
            buffer |= code << held;
            held += 9;
            while (held >= 8)
            {
                bits.Add((byte)buffer);
                buffer >>= 8;
                held -= 8;
            }
        }
        if (held > 0) bits.Add((byte)buffer);
        return [.. bits];
    }

    /// <summary>
    /// A 7z archive: the signature header, the files' bytes as one stream through the Copy coder, and the header describing it — the
    /// stream, its one folder, the files as its substreams with their CRCs, and their names.
    /// </summary>
    private static byte[] SevenZip((string Name, byte[] Content)[] files)
    {
        var packed = files.SelectMany(f => f.Content).ToArray();

        using var h = new MemoryStream();
        h.WriteByte(0x01);   // Header
        h.WriteByte(0x04);   // MainStreamsInfo
        h.WriteByte(0x06);   // PackInfo
        Number(h, 0);        // pack position
        Number(h, 1);        // one pack stream
        h.WriteByte(0x09);   // its size
        Number(h, (ulong)packed.Length);
        h.WriteByte(0x00);
        h.WriteByte(0x07);   // UnPackInfo
        h.WriteByte(0x0B);   // Folder
        Number(h, 1);
        h.WriteByte(0x00);   // not external
        Number(h, 1);        // one coder
        h.WriteByte(0x01);   // a one-byte codec id, simple, no attributes
        h.WriteByte(0x00);   // Copy
        h.WriteByte(0x0C);   // CodersUnPackSize
        Number(h, (ulong)packed.Length);
        h.WriteByte(0x00);
        h.WriteByte(0x08);   // SubStreamsInfo
        h.WriteByte(0x0D);   // NumUnPackStream
        Number(h, (ulong)files.Length);
        h.WriteByte(0x09);   // sizes of all but the last
        foreach (var f in files.Take(files.Length - 1)) Number(h, (ulong)f.Content.Length);
        h.WriteByte(0x0A);   // CRCs
        h.WriteByte(0x01);   // all defined
        foreach (var f in files) Le32(h, Crc32(f.Content));
        h.WriteByte(0x00);
        h.WriteByte(0x00);   // end of MainStreamsInfo
        h.WriteByte(0x05);   // FilesInfo
        Number(h, (ulong)files.Length);
        var names = files.SelectMany(f => Encoding.Unicode.GetBytes(f.Name + "\0")).ToArray();
        h.WriteByte(0x11);   // Names
        Number(h, (ulong)(1 + names.Length));
        h.WriteByte(0x00);   // not external
        h.Write(names);
        h.WriteByte(0x00);   // end of FilesInfo
        h.WriteByte(0x00);   // end of Header
        var header = h.ToArray();

        var start = new byte[20];
        BinaryPrimitives.WriteUInt64LittleEndian(start, (ulong)packed.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(start.AsSpan(8), (ulong)header.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(start.AsSpan(16), Crc32(header));

        using var archive = new MemoryStream();
        archive.Write([(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C, 0x00, 0x04]);
        Le32(archive, Crc32(start));
        archive.Write(start);
        archive.Write(packed);
        archive.Write(header);
        return archive.ToArray();

        // 7z's own number: the first byte's leading ones count the bytes that follow, little-endian.
        static void Number(Stream s, ulong value)
        {
            byte first = 0, mask = 0x80;
            int i;
            for (i = 0; i < 8; i++)
            {
                if (value < (1UL << (7 * (i + 1))))
                {
                    first |= (byte)(value >> (8 * i));
                    break;
                }
                first |= mask;
                mask >>= 1;
            }
            s.WriteByte(first);
            for (; i > 0; i--)
            {
                s.WriteByte((byte)value);
                value >>= 8;
            }
        }
    }

    /// <summary>
    /// A RAR 5 archive of stored files: the signature, the main archive header, a file header and its data for each file, and the end
    /// of the archive — every header led by the CRC-32 of the rest of it.
    /// </summary>
    private static byte[] Rar5((string Name, byte[] Content)[] files)
    {
        using var rar = new MemoryStream();
        rar.Write([0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00]);
        Header(rar, type: 1, flags: 0, body => Vint(body, 0));   // main archive header: no archive flags

        foreach (var (name, content) in files)
        {
            Header(rar, type: 2, flags: 0x0002, body =>              // a data area follows
            {
                Vint(body, (ulong)content.Length);                   // the data area's size
                Vint(body, 0x0004);                                   // file flags: the data's CRC-32 is recorded
                Vint(body, (ulong)content.Length);                   // unpacked size
                Vint(body, 0x20);                                     // attributes: archive
                Le32(body, Crc32(content));
                Vint(body, 0);                                        // compression: version 0, stored
                Vint(body, 0);                                        // made on Windows
                var utf8 = Utf8(name);
                Vint(body, (ulong)utf8.Length);
                body.Write(utf8);
            });
            rar.Write(content);
        }

        Header(rar, type: 5, flags: 0, body => Vint(body, 0));   // end of archive
        return rar.ToArray();

        static void Header(Stream s, ulong type, ulong flags, Action<Stream> write)
        {
            using var fields = new MemoryStream();
            Vint(fields, type);
            Vint(fields, flags);
            write(fields);
            using var sized = new MemoryStream();
            Vint(sized, (ulong)fields.Length);
            fields.Position = 0;
            fields.CopyTo(sized);
            var bytes = sized.ToArray();
            Le32(s, Crc32(bytes));
            s.Write(bytes);
        }

        static void Vint(Stream s, ulong v)
        {
            while (v >= 0x80)
            {
                s.WriteByte((byte)(v | 0x80));
                v >>= 7;
            }
            s.WriteByte((byte)v);
        }
    }

    /// <summary>
    /// A Chrome extension as the store ships one: <c>Cr24</c>, format version 3, the length of the header that follows — here a
    /// CrxFileHeader holding only its signed data, the extension's id — then the zip.
    /// </summary>
    private static byte[] Crx3(byte[] zip)
    {
        byte[] signedData = [0x0A, 16, .. Enumerable.Range(0, 16).Select(i => (byte)(0xA0 + i))];   // SignedData { crx_id }
        byte[] header = [0x82, 0xF1, 0x04, (byte)signedData.Length, .. signedData];                  // field 10000: signed_header_data
        var crx = new byte[12 + header.Length + zip.Length];
        "Cr24"u8.CopyTo(crx);
        BinaryPrimitives.WriteUInt32LittleEndian(crx.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(crx.AsSpan(8), (uint)header.Length);
        header.CopyTo(crx, 12);
        zip.CopyTo(crx, 12 + header.Length);
        return crx;
    }

    private static void Le32(Stream s, uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        s.Write(b);
    }

    /// <summary>The CRC-32 every one of these formats checks with (ISO 3309, reflected).</summary>
    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }
}
