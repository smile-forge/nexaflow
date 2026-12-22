using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.Features.Images.Model;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using SkiaSharp;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// Ratings kept in the pictures' own files, as Windows keeps them: the stars and Windows' percentage in the XMP packet, read
/// back by Nexaflow and by Windows' own property system — what File Explorer's Rating column shows — with the rest of the file,
/// its pixels and its date modified as they were; and the pictures that cannot hold one saying why.
/// </summary>
[TestClass]
[CoversNode("images-rating")]
public class PictureRatingsTests
{
    private string _dir = string.Empty;
    private ImageEditingServices _services = null!;

    [TestInitialize]
    public void Make()
    {
        _dir = TestTemp.CreateSubdirectory("nexaflow-ratings-").FullName;
        _services = new ImageEditingServices(VirtualFileSystem.Instance);
    }

    [TestCleanup]
    public void Clean()
    {
        _services.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Picture(string name, SKEncodedImageFormat format)
    {
        using var bitmap = EditingFixtures.Flat(48, 32, new SKColor(40, 120, 200));
        using var data = bitmap.Encode(format, 90);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private string Tiff(string name)
    {
        using var bitmap = EditingFixtures.Flat(48, 32, new SKColor(40, 120, 200));
        using var picture = SKImage.FromBitmap(bitmap);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, _services.Encoders.Encode(picture, ImageContainer.Tiff, new EncodeOptions(90), MetadataBlocks.None));
        return path;
    }

    // ── The packet ──────────────────────────────────────────────────────

    [TestMethod]
    public void APacket_SaysTheStars_AndWindowsPercentage_AndKeepsWhatElseItSaid()
    {
        var titled = Encoding.UTF8.GetBytes(
            """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title><rdf:Alt><rdf:li xml:lang="x-default">Harbour</rdf:li></rdf:Alt></dc:title></rdf:Description></rdf:RDF></x:xmpmeta>""");

        var rated = XmpRating.With(titled, PictureRating.FromStars(4));
        var text = Encoding.UTF8.GetString(rated);

        Assert.AreEqual(PictureRating.FromStars(4), XmpRating.Read(rated));
        StringAssert.Contains(text, "Harbour", "the title it already had stays");
        StringAssert.Contains(text, "MicrosoftPhoto:Rating=\"75\"", "beside the stars, Windows' percentage for four");
        StringAssert.Contains(text, "<?xpacket end=\"w\"?>", "a packet others can change in place");
    }

    [TestMethod]
    public void Rejected_IsMinusOne_Unrated_TakesTheRatingOut_AndWindowsCopyAloneIsRead()
    {
        var rejected = XmpRating.With([], PictureRating.Rejected);
        Assert.AreEqual(PictureRating.Rejected, XmpRating.Read(rejected));
        StringAssert.Contains(Encoding.UTF8.GetString(rejected), "xmp:Rating=\"-1\"", "rejected as Lightroom and Bridge write it");

        Assert.AreEqual(PictureRating.None, XmpRating.Read(XmpRating.With(rejected, PictureRating.None)));

        var windowsOnly = Encoding.UTF8.GetBytes(
            """<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#"><rdf:Description rdf:about="" xmlns:MicrosoftPhoto="http://ns.microsoft.com/photo/1.0/"><MicrosoftPhoto:Rating>50</MicrosoftPhoto:Rating></rdf:Description></rdf:RDF></x:xmpmeta>""");
        Assert.AreEqual(PictureRating.FromStars(3), XmpRating.Read(windowsOnly), "a percentage Windows wrote alone reads as its stars");
    }

    [TestMethod]
    public void WindowsOwnRatingTags_AreKeptInStep_WhereAPictureHasThem()
    {
        var writer = new TiffWriter(bigEndian: false);
        var root = new TiffDirectory();
        root.Set(writer.Shorts(ExifBlock.RatingTag, 2));
        root.Set(writer.Shorts(ExifBlock.RatingPercentTag, 25));
        var exif = writer.Write(root);

        var rated = ExifBlock.Rated(exif, PictureRating.FromStars(4));

        var directory = TiffReader.Open(rated)!.ReadDirectory(TiffReader.Open(rated)!.FirstDirectoryOffset, out _)!;
        Assert.AreEqual(4, BitConverter.ToUInt16(directory.Find(ExifBlock.RatingTag)!.Value));
        Assert.AreEqual(75, BitConverter.ToUInt16(directory.Find(ExifBlock.RatingPercentTag)!.Value));
    }

    // ── The file ────────────────────────────────────────────────────────

    [TestMethod]
    [DataRow("photo.jpg", SKEncodedImageFormat.Jpeg)]
    [DataRow("photo.png", SKEncodedImageFormat.Png)]
    [DataRow("photo.webp", SKEncodedImageFormat.Webp)]
    public async Task ARating_IsWrittenIntoThePicture_ItsPixelsAndDateModifiedAsTheyWere(string name, SKEncodedImageFormat format)
    {
        var path = Picture(name, format);
        var modified = new DateTime(2024, 5, 1, 9, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, modified);
        using var before = SKBitmap.Decode(path);

        await _services.Ratings.WriteAsync(path, PictureRating.FromStars(4));

        Assert.AreEqual(PictureRating.FromStars(4), _services.Ratings.Read(path), "read back from the file");
        Assert.AreEqual(modified, File.GetLastWriteTimeUtc(path), "its date modified as it was");
        using var after = SKBitmap.Decode(path);
        CollectionAssert.AreEqual(before.Bytes, after.Bytes, "and its pixels untouched");
        Assert.AreEqual(0, Directory.GetFiles(_dir, "*.rating").Length, "nothing left beside it");

        await _services.Ratings.WriteAsync(path, PictureRating.Rejected);
        Assert.AreEqual(PictureRating.Rejected, _services.Ratings.Read(path), "rated again, it says the new rating");
    }

    [TestMethod]
    public async Task ATiff_IsRated_WithTheNewPacketAddedAtItsEnd_AndStillReads()
    {
        var path = Tiff("scan.tif");

        await _services.Ratings.WriteAsync(path, PictureRating.FromStars(2));
        Assert.AreEqual(PictureRating.FromStars(2), _services.Ratings.Read(path), "a directory of its own, with the entry, added");

        await _services.Ratings.WriteAsync(path, PictureRating.FromStars(5));
        Assert.AreEqual(PictureRating.FromStars(5), _services.Ratings.Read(path), "then the entry pointed at a newer packet");

        using var decoded = await _services.DecodeAsync(path, null);
        Assert.AreEqual(48, decoded.SourceSize.Width, "and the picture still opens as it was");
    }

    [TestMethod]
    public void APictureWithNoPlaceForOne_OrReadOnly_SaysWhy()
    {
        Assert.AreEqual(RatingRefusal.Format, _services.Ratings.WhyNotRateable(Path.Combine(_dir, "anim.gif")));
        Assert.AreEqual(RatingRefusal.Format, _services.Ratings.WhyNotRateable(Path.Combine(_dir, "old.bmp")));

        var locked = Picture("locked.jpg", SKEncodedImageFormat.Jpeg);
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        try { Assert.AreEqual(RatingRefusal.ReadOnly, _services.Ratings.WhyNotRateable(locked)); }
        finally { File.SetAttributes(locked, FileAttributes.Normal); }

        Assert.AreEqual(RatingRefusal.None, _services.Ratings.WhyNotRateable(Picture("fine.jpg", SKEncodedImageFormat.Jpeg)));
    }

    /// <summary>A rating's file is put in the picture's place, which is empty for an instant: the picture is one that can be rated throughout.</summary>
    [TestMethod]
    public async Task APictureBeingRated_CanBeRatedAllTheWhile()
    {
        var path = Picture("busy.png", SKEncodedImageFormat.Png);
        var writing = Task.Run(async () =>
        {
            for (var round = 0; round < 60; round++) await _services.Ratings.WriteAsync(path, PictureRating.FromStars(1 + round % 5));
        });

        while (!writing.IsCompleted) Assert.AreEqual(RatingRefusal.None, _services.Ratings.WhyNotRateable(path));
        await writing;
    }

    // ── Windows reads it ────────────────────────────────────────────────

    // ── A photo is known by its picture ─────────────────────────────────

    [TestMethod]
    [CoversNode("images-recipe")]
    public async Task ARatedPhoto_KeepsItsEdits_AndWhatThePictureToolsMadeOfIt()
    {
        var path = Picture("edited.jpg", SKEncodedImageFormat.Jpeg);
        _services.Recipes.Save(path, ImageRecipe.Identity with { Geometry = RecipeGeometry.Identity with { QuarterTurns = 1 } });
        var kept = new Nexaflow.Features.Images.Editing.Kept.KeptFiles(Directory.CreateDirectory(Path.Combine(_dir, "kept")).FullName, long.MaxValue, ".png");
        File.WriteAllText(kept.PathOf(path, "restored"), "made");

        await _services.Ratings.WriteAsync(path, PictureRating.FromStars(5));

        Assert.AreEqual(RecipeLoadStatus.Loaded, _services.Recipes.Load(path).Status, "a rating is metadata: the photo is the same picture, its edits still its edits");
        Assert.IsNotNull(kept.Find(path, "restored"), "and what the picture tools made of it is still found");
    }

    [TestMethod]
    [CoversNode("images-recipe")]
    public async Task EditsFingerprintedByTheirWholeFile_AreKnownByThePictureOnceOpened_AndSurviveARating()
    {
        var path = Picture("older.jpg", SKEncodedImageFormat.Jpeg);
        var legacy = SourceFingerprint.Of(path) with { PictureHash = null };
        _services.Recipes.Save(path, ImageRecipe.Identity with { Source = legacy, Geometry = RecipeGeometry.Identity with { QuarterTurns = 2 } });

        var opened = _services.Recipes.Load(path);
        Assert.AreEqual(RecipeLoadStatus.Loaded, opened.Status);
        Assert.IsNotNull(opened.Recipe!.Source!.PictureHash, "matched as it was, then known by its picture");

        await _services.Ratings.WriteAsync(path, PictureRating.FromStars(3));
        Assert.AreEqual(RecipeLoadStatus.Loaded, _services.Recipes.Load(path).Status);
    }

    [TestMethod]
    [CoversNode("images-recipe")]
    public void APhotoWhosePictureChanged_StillAsksAboutItsEdits()
    {
        var path = Picture("changed.jpg", SKEncodedImageFormat.Jpeg);
        _services.Recipes.Save(path, ImageRecipe.Identity with { Geometry = RecipeGeometry.Identity with { QuarterTurns = 1 } });

        using (var other = EditingFixtures.Flat(48, 32, new SKColor(200, 40, 40)))
        using (var data = other.Encode(SKEncodedImageFormat.Jpeg, 90))
            File.WriteAllBytes(path, data.ToArray());
            // Written later than the photo it replaces, as any other picture put in its place is: two writes inside one tick of the clock, at
            // one length, would pass the fingerprint's quick look, and the picture's own data would never be asked.
            File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));

        Assert.AreEqual(RecipeLoadStatus.SourceChanged, _services.Recipes.Load(path).Status, "another picture in its place is not the photo the edits were made for");
    }

    [TestMethod]
    [DataRow("explorer.jpg", SKEncodedImageFormat.Jpeg)]
    public async Task Windows_ReadsTheRating_AsFileExplorerShowsIt(string name, SKEncodedImageFormat format)
    {
        var path = Picture(name, format);

        await _services.Ratings.WriteAsync(path, PictureRating.FromStars(4));

        Assert.AreEqual(75u, WindowsRating(path), "Windows' property system reads four stars, the percentage Explorer shows as ★★★★");
    }

    // System.Rating as Windows' own property system reads it from the file — what File Explorer's Rating column shows.
    private static uint? WindowsRating(string path)
    {
        var store = typeof(IPropertyStore).GUID;
        SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref store, out var properties);
        try
        {
            var rating = new PropertyKey(new Guid("64440492-4C8B-11D1-8B70-080036B11A03"), 9);
            properties.GetValue(ref rating, out var value);
            return value.Type == 19 /* VT_UI4 */ ? value.Number : null;
        }
        finally
        {
            Marshal.ReleaseComObject(properties);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr bindContext, int flags, ref Guid riid, out IPropertyStore store);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey(Guid format, uint id)
    {
        public Guid Format = format;
        public uint Id = id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint Number;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropertyValue value);
        void SetValue(ref PropertyKey key, ref PropertyValue value);
        void Commit();
    }
}
