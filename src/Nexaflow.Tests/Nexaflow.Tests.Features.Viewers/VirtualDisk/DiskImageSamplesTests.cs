using System.IO;
using System.Linq;
using Nexaflow.Features.VirtualDisk.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.VirtualDisk;

/// <summary>
/// Every image in the corpus's <c>disk-formats/</c> — each written from its format's specification, not by the library that reads it —
/// opens through the disk image reader the page browses with, and holds the file put on it, word for word.
/// </summary>
[TestClass]
[CoversNode("vdisk-vfs")]
public class DiskImageSamplesTests
{
    [TestMethod]
    [DataRow("floppy.img")]
    [DataRow("floppy.vhd")]
    [DataRow("floppy.vhdx")]
    [DataRow("floppy.vmdk")]
    [DataRow("floppy.vdi")]
    [DataRow("floppy.dmg")]
    [DataRow("disc.iso")]
    public void ADiskImageSample_HoldsTheFilePutOnIt(string name)
    {
        using var reader = new DiskImageReader(File.OpenRead(TestSampleData.Path("disk-formats", name)), name);

        var files = reader.EnumerateAll().Where(e => !e.IsDirectory).ToList();
        var readme = files.SingleOrDefault(e => Path.GetFileName(e.Name).StartsWith("README.TXT", StringComparison.OrdinalIgnoreCase));
        Assert.IsNotNull(readme, $"{name} holds: {string.Join(", ", files.Select(f => f.Name))}");

        using var text = new StreamReader(reader.OpenFile(readme.Name));
        Assert.AreEqual(DiskImageSamples.Readme, text.ReadToEnd(), name);
    }
}
