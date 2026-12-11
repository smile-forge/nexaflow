using System.Text;

using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.StarView;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.StarView;

/// <summary>
/// A StarView metafile — what LibreOffice keeps standing for a chart or a formula — laid as the marks it draws: its size from its map mode,
/// shapes filled and outlined in the colours set before them, words in their font at the size and place given, and what a push keeps put
/// back by its pop.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class StarViewPicturesTests
{
    /// <summary>A metafile writer as LibreOffice's writes one, a hundredth of a millimetre to its unit.</summary>
    private sealed class Svm
    {
        private readonly MemoryStream _actions = new();
        private int _count;

        private static void U16(Stream to, int value) => to.Write(BitConverter.GetBytes((ushort)value));
        private static void U32(Stream to, uint value) => to.Write(BitConverter.GetBytes(value));
        private static void I32(Stream to, int value) => to.Write(BitConverter.GetBytes(value));

        /// <summary>A block as the format writes one: its version, its length, then what it holds.</summary>
        private static void Compat(Stream to, int version, Action<Stream> write)
        {
            using var body = new MemoryStream();
            write(body);
            U16(to, version);
            U32(to, (uint)body.Length);
            body.Position = 0;
            body.CopyTo(to);
        }

        private Svm Action(int type, int version, Action<Stream> write)
        {
            U16(_actions, type);
            Compat(_actions, version, write);
            _count++;
            return this;
        }

        private static void MapMode(Stream to) => Compat(to, 1, map =>
        {
            U16(map, 0);
            I32(map, 0); I32(map, 0);
            I32(map, 1); I32(map, 1); I32(map, 1); I32(map, 1);
            map.WriteByte(1);
        });

        public Svm FillColour(uint colour) => Action(133, 1, to => { U32(to, colour); to.WriteByte(1); });

        public Svm LineColour(uint? colour) => Action(132, 1, to => { U32(to, colour ?? 0); to.WriteByte(colour is null ? (byte)0 : (byte)1); });

        public Svm Rect(int left, int top, int right, int bottom) => Action(103, 1, to => { I32(to, left); I32(to, top); I32(to, right); I32(to, bottom); });

        public Svm Push() => Action(139, 1, to => U16(to, 0xFFFF));

        public Svm Pop() => Action(140, 1, _ => { });

        public Svm TextAlign(int align) => Action(136, 1, to => U16(to, align));

        public Svm Font(string family, int height) => Action(138, 1, to => Compat(to, 1, font =>
        {
            var name = Encoding.Latin1.GetBytes(family);
            U16(font, name.Length); font.Write(name);
            U16(font, 0);
            I32(font, 0); I32(font, height);
            U16(font, 0xFFFF); U16(font, 0); U16(font, 0); U16(font, 5); U16(font, 0); U16(font, 0); U16(font, 0); U16(font, 0); U16(font, 0);
            U16(font, 0);
            font.WriteByte(0); font.WriteByte(0); font.WriteByte(0); font.WriteByte(0);
        }));

        public Svm TextArray(int x, int y, string said, int width) => Action(113, 2, to =>
        {
            I32(to, x); I32(to, y);
            U32(to, (uint)said.Length); to.Write(Encoding.Unicode.GetBytes(said));
            U16(to, 0); U16(to, said.Length);
            U32(to, (uint)said.Length);
            for (var at = 1; at <= said.Length; at++) I32(to, width * at / said.Length);
            U16(to, said.Length); to.Write(Encoding.Unicode.GetBytes(said));
        });

        /// <summary>A bitmap of <paramref name="bmp"/>, a BMP file's bytes, scaled into a rectangle.</summary>
        public Svm BitmapScaled(byte[] bmp, int x, int y, int width, int height) => Action(117, 1, to => { to.Write(bmp); I32(to, x); I32(to, y); I32(to, width); I32(to, height); });

        public byte[] Bytes(int width, int height)
        {
            using var file = new MemoryStream();
            file.Write("VCLMTF"u8);
            Compat(file, 1, header =>
            {
                U32(header, 0);
                MapMode(header);
                I32(header, width); I32(header, height);
                U32(header, (uint)_count);
            });
            file.Write(_actions.ToArray());
            return file.ToArray();
        }
    }

    private const double DipsPerHundredthMillimetre = 96 / 2540.0;

    private static (LayoutTree Tree, double Width, double Height) Laid(byte[] bytes) =>
        StarViewPictures.Laid(AvaloniaMedium.OnThisThread, bytes) ?? throw new AssertFailedException("not read as a StarView metafile");

    private static IEnumerable<LayoutMark> Marks(LayoutTree tree) => tree.Root.SelfAndDescendants().SelectMany(piece => piece.Marks.ToArray());

    [TestMethod]
    public void ItIsAsLargeAsItsMapModeSays()
    {
        var (_, width, height) = Laid(new Svm().Bytes(8000, 4000));

        Assert.AreEqual(8000 * DipsPerHundredthMillimetre, width, 0.01, "eight centimetres across");
        Assert.AreEqual(4000 * DipsPerHundredthMillimetre, height, 0.01);
    }

    [TestMethod]
    public void ARectangle_IsFilledAndOutlinedInTheColoursSetBeforeIt()
    {
        var (tree, _, _) = Laid(new Svm().FillColour(0x004A7EBB).LineColour(null).Rect(1000, 1000, 3000, 2000).Bytes(8000, 4000));

        var shape = Marks(tree).OfType<GeometryMark>().Single();
        Assert.AreEqual(1000 * DipsPerHundredthMillimetre, shape.Covers.X, 0.01);
        Assert.AreEqual(2000 * DipsPerHundredthMillimetre, shape.Covers.Width, 0.01);
        Assert.IsNotNull(shape.Fill, "filled");
        Assert.IsNull(shape.Stroke, "with no line, the line colour being set to none");
    }

    [TestMethod]
    public void Words_AreSetInTheirFont_AtTheSizeAndPlaceGiven()
    {
        // Arial three and a half millimetres tall, its baseline at the point given.
        var (tree, _, _) = Laid(new Svm().Font("Arial", 353).TextAlign(1).TextArray(1000, 2000, "Zeile 1", 1005).Bytes(8000, 4000));

        var words = Marks(tree).OfType<TextMark>().Single();
        var size = 353 * DipsPerHundredthMillimetre;

        Assert.AreEqual("Zeile 1", words.Glyphs.Text);
        Assert.IsTrue(words.Glyphs.Height is var tall && tall > size * 0.9 && tall < size * 1.5, $"a line of text {size:0.0} pixels tall: {words.Glyphs.Height:0.0}");
        Assert.AreEqual(2000 * DipsPerHundredthMillimetre, words.At.Y + words.Glyphs.Baseline, 0.5, "its baseline on the point given");
        Assert.AreEqual(1000 * DipsPerHundredthMillimetre, words.At.X, 0.5);
    }

    [TestMethod]
    public void WhatAPushKeeps_ItsPopPutsBack()
    {
        var (tree, _, _) = Laid(new Svm().FillColour(0x00FF0000).Push().FillColour(0x0000FF00).Rect(0, 0, 100, 100).Pop().Rect(200, 0, 300, 100).Bytes(400, 100));

        var fills = Marks(tree).OfType<GeometryMark>().Select(mark => mark.Fill).ToList();
        Assert.AreEqual(2, fills.Count);
        Assert.AreNotEqual(fills[0], fills[1], "the second drawn in the colour set before the push, not the one set after it");
    }

    [TestMethod]
    public void ABitmap_IsDrawnIntoTheRectangleItIsScaledTo()
    {
        // Two pixels by two, twenty-four bits each, red.
        var bmp = new byte[54 + 16];
        "BM"u8.CopyTo(bmp);
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(2).CopyTo(bmp, 18);
        BitConverter.GetBytes(2).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);
        for (var row = 0; row < 2; row++)
            for (var column = 0; column < 2; column++)
                bmp[54 + (row * 8) + (column * 3) + 2] = 0xFF;

        var (tree, _, _) = Laid(new Svm().BitmapScaled(bmp, 1000, 500, 2000, 1000).Bytes(4000, 2000));

        var picture = Marks(tree).OfType<PictureMark>().Single();
        Assert.AreEqual(1000 * DipsPerHundredthMillimetre, picture.Bounds.X, 0.01);
        Assert.AreEqual(2000 * DipsPerHundredthMillimetre, picture.Bounds.Width, 0.01, "as wide as it is scaled to, not as its two pixels");
    }
}
