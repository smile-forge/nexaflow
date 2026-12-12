using System.IO;
using Nexaflow.Features.Compressed.Codecs;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using ModernNs = Nexaflow.Features.Compressed.Modern;
using SharpCompressNs = Nexaflow.Features.Compressed.SharpCompress;

namespace Nexaflow.Tests.Features.Compressed;

/// <summary>
/// Every archive in the corpus's <c>archive-formats/</c> reads back through the app's virtual file system with every handler and
/// codec the app registers: what the file browses into holds the bytes written into it. The sweeps open these by double-click;
/// this is what proves the browsing found what was there, for the formats written by hand as much as for the ones a library wrote.
/// </summary>
[TestClass]
[CoversNode("compressed-backends")]
public class ArchiveFormatSamplesTests
{
    private const string Readme = "# Archive sample\nA text file inside the archive.\n";
    private const string Note = "A single compressed note.\n";

    [TestMethod]
    [DataRow("library.jar", "META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nCreated-By: Nexaflow\r\n\r\n")]
    [DataRow("site.war", "index.html", "<h1>Hello</h1>\n")]
    [DataRow("suite.ear", "META-INF/application.xml", null)]
    [DataRow("app.apk", "AndroidManifest.xml", null)]
    [DataRow("widgets.aar", "R.txt", "int string app 0x7f010000\n")]
    [DataRow("app.ipa", "Payload/App.app/Info.plist", null)]
    [DataRow("places.kmz", "doc.kml", null)]
    [DataRow("Sample.1.0.0.nupkg", "Sample.nuspec", null)]
    [DataRow("extension.vsix", "extension.vsixmanifest", null)]
    [DataRow("addon.xpi", "manifest.json", "{ \"manifest_version\": 2, \"name\": \"Sample\", \"version\": \"1.0\" }\n")]
    [DataRow("sample-1.0-py3-none-any.whl", "sample/__init__.py", "__version__ = \"1.0\"\n")]
    [DataRow("extension.crx", "manifest.json", "{ \"manifest_version\": 3, \"name\": \"Sample\", \"version\": \"1.0\" }\n")]
    [DataRow("note.br", "note", Note)]
    [DataRow("note.bz2", "note", Note)]
    [DataRow("note.lz", "note", Note)]
    [DataRow("note.lzma", "note", Note)]
    [DataRow("note.lz4", "note", Note)]
    [DataRow("note.zst", "note", Note)]
    [DataRow("note.xz", "note", Note)]
    [DataRow("note.Z", "note", Note)]
    [DataRow("bundle.tar.br", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.bz2", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.lz", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.lzma", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.lz4", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.zst", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.xz", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tar.Z", "bundle.tar/readme.txt", "compressed\n")]
    [DataRow("bundle.tgz", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tbz2", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.txz", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.tzst", "bundle.tar/readme.txt", Readme)]
    [DataRow("bundle.taz", "bundle.tar/readme.txt", "compressed\n")]
    [DataRow("bundle.7z", "readme.txt", Readme)]
    [DataRow("bundle.7z", "data.json", "{ \"name\": \"sample\", \"values\": [1, 2, 3] }\n")]
    [DataRow("bundle.rar", "readme.txt", Readme)]
    [DataRow("bundle.rar", "data.json", "{ \"name\": \"sample\", \"values\": [1, 2, 3] }\n")]
    public void AnArchiveSample_BrowsesIntoWhatWasWritten(string fileName, string innerPath, string? expected)
    {
        var archive = TestSampleData.Path("archive-formats", fileName);
        var inner = Path.Combine(archive, innerPath.Replace('/', Path.DirectorySeparatorChar));

        var text = Vfs().ReadAllText(inner);

        if (expected is null) StringAssert.StartsWith(text, "<?xml", $"{fileName}: {innerPath}");
        else Assert.AreEqual(expected, text, $"{fileName}: {innerPath}");
    }

    /// <summary>The file system the app browses with: every archive handler and stream codec it registers.</summary>
    private static VirtualFileSystem Vfs()
    {
        var vfs = new VirtualFileSystem();
        vfs.RegisterHandler(new ZipArchiveHandler());
        vfs.RegisterHandler(new SharpCompressNs.SharpCompressHandler());
        vfs.RegisterHandler(new ModernNs.ModernCompressionHandler());
        vfs.RegisterHandler(new BrotliArchiveHandler());
        vfs.RegisterCodec(new GzipCodec());
        vfs.RegisterCodec(new BrotliCodec());
        vfs.RegisterCodec(new ModernNs.ZstdCodec());
        vfs.RegisterCodec(new ModernNs.Lz4Codec());
        vfs.RegisterCodec(new SharpCompressNs.Bzip2Codec());
        return vfs;
    }
}
