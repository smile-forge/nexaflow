using System.Text;

using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Metafiles;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Markdown.Metafiles;

/// <summary>
/// A Windows metafile played here, as GDI and GDI+ play one: as large as its frame says; shapes in the brush and pen selected before them;
/// what a save keeps put back by its restore; each character where its advances put it; a mask and its picture drawn as one, the page left
/// to show where they leave it; and EMF+ drawing instead of the GDI records that stand in for it, until it hands the device back.
/// </summary>
[TestClass]
[CoversNode("docx-drawings")]
public class MetafilePicturesTests
{
    /// <summary>An enhanced metafile written record by record, on a reference device of 96 pixels to the inch, a unit to a pixel.</summary>
    private sealed class Emf
    {
        private readonly MemoryStream _records = new();
        private int _count;
        private int _handles = 1;

        private Emf Record(uint type, params int[] fields)
        {
            Record(type, fields.SelectMany(BitConverter.GetBytes).ToArray());
            return this;
        }

        private void Record(uint type, byte[] data)
        {
            var padded = (data.Length + 3) / 4 * 4;
            _records.Write(BitConverter.GetBytes(type));
            _records.Write(BitConverter.GetBytes(8 + padded));
            _records.Write(data);
            _records.Write(new byte[padded - data.Length]);
            _count++;
        }

        private static int Colour(uint rgb) => (int)(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF));

        public Emf Brush(uint rgb)
        {
            var handle = _handles++;
            return Record(39, handle, 0, Colour(rgb), 0).Record(37, handle);
        }

        public Emf Pen(int width, uint rgb)
        {
            var handle = _handles++;
            return Record(38, handle, 0, width, 0, Colour(rgb)).Record(37, handle);
        }

        /// <summary>No pen at all: the stock one that draws nothing.</summary>
        public Emf NoPen() => Record(37, unchecked((int)0x80000008));

        public Emf Rectangle(int left, int top, int right, int bottom) => Record(43, left, top, right, bottom);

        public Emf Line(int x0, int y0, int x1, int y1) => Record(27, x0, y0).Record(54, x1, y1);

        public Emf Save() => Record(33);

        public Emf Restore() => Record(34, -1);

        public Emf TextAlign(int align) => Record(22, align);

        /// <summary>Words at a point, each character as far on from the last as its advance says.</summary>
        public Emf Words(int x, int y, string said, params int[] advances)
        {
            var data = new List<byte>();
            void Int(int value) => data.AddRange(BitConverter.GetBytes(value));
            foreach (var field in new[] { 0, 0, -1, -1, 1 }) Int(field);
            data.AddRange(BitConverter.GetBytes(1f));
            data.AddRange(BitConverter.GetBytes(1f));

            // The EMRTEXT: where, how many, where the characters are, the options, the rectangle, where the advances are.
            // Past the record's own eight bytes, its bounds and scales (28), and the EMRTEXT (40).
            var charactersAt = 8 + 28 + 40;
            var advancesAt = charactersAt + ((said.Length * 2) + 3) / 4 * 4;
            foreach (var field in new[] { x, y, said.Length, charactersAt, 0, 0, 0, -1, -1, advancesAt }) Int(field);
            data.AddRange(Encoding.Unicode.GetBytes(said));
            while (data.Count + 8 < advancesAt) data.Add(0);
            foreach (var advance in advances) Int(advance);
            Record(84, [.. data]);
            return this;
        }

        /// <summary>A bitmap one bit deep, its rows given top first as strings of 0 and 1, drawn by a raster operation into a rectangle.</summary>
        public Emf Bits(int x, int y, string[] rows, uint operation)
        {
            var (across, down) = (rows[0].Length, rows.Length);
            var stride = (across + 31) / 32 * 4;
            var bits = new byte[stride * down];
            for (var row = 0; row < down; row++)
                for (var column = 0; column < across; column++)
                    if (rows[down - 1 - row][column] == '1') bits[(row * stride) + (column / 8)] |= (byte)(0x80 >> (column % 8));

            var info = new List<byte>();
            foreach (var field in new[] { 40, across, down }) info.AddRange(BitConverter.GetBytes(field));
            info.AddRange(BitConverter.GetBytes((short)1));
            info.AddRange(BitConverter.GetBytes((short)1));
            foreach (var field in new[] { 0, 0, 0, 0, 2, 0, 0x000000, 0xFFFFFF }) info.AddRange(BitConverter.GetBytes(field));

            const int Fixed = 80;
            var data = new List<byte>();
            foreach (var field in new[] { 0, 0, -1, -1, x, y, 0, 0, across, down, Fixed, info.Count, Fixed + info.Count, bits.Length, 0, (int)operation, across, down })
                data.AddRange(BitConverter.GetBytes(field));
            data.AddRange(info);
            data.AddRange(bits);
            Record(81, [.. data]);
            return this;
        }

        /// <summary>EMF+ records, in a comment: a dual header, then what is given.</summary>
        public Emf Plus(params byte[][] records)
        {
            var data = new List<byte>();
            data.AddRange(BitConverter.GetBytes(4 + records.Sum(record => record.Length)));
            data.AddRange("EMF+"u8.ToArray());
            foreach (var record in records) data.AddRange(record);
            Record(70, [.. data]);
            return this;
        }

        public static byte[] PlusRecord(ushort type, ushort flags, params int[] fields)
        {
            var data = fields.SelectMany(BitConverter.GetBytes).ToArray();
            return [.. BitConverter.GetBytes(type), .. BitConverter.GetBytes(flags), .. BitConverter.GetBytes(12 + data.Length),
                    .. BitConverter.GetBytes(data.Length), .. data];
        }

        public byte[] Bytes(int width, int height)
        {
            var file = new MemoryStream();
            void Int(int value) => file.Write(BitConverter.GetBytes(value));

            // The header: bounds, a frame in hundredths of a millimetre, the signature, and a device of 96 pixels to the inch.
            Int(1);
            Int(108);
            foreach (var field in new[] { 0, 0, width - 1, height - 1 }) Int(field);
            foreach (var field in new[] { 0, 0, (int)Math.Round(width * 2540 / 96.0), (int)Math.Round(height * 2540 / 96.0) }) Int(field);
            Int(0x464D4520);
            Int(0x10000);
            Int(108 + (int)_records.Length + 20);
            Int(_count + 2);
            file.Write(BitConverter.GetBytes((short)_handles));
            file.Write(BitConverter.GetBytes((short)0));
            foreach (var field in new[] { 0, 0, 0, 960, 960, 254, 254, 0, 0, 0, 254000, 254000 }) Int(field);
            _records.WriteTo(file);
            foreach (var field in new[] { 14, 20, 0, 16, 20 }) Int(field);
            return file.ToArray();
        }
    }

    private static (LayoutTree Tree, double Width, double Height) Laid(byte[] bytes) =>
        MetafilePictures.Laid(AvaloniaMedium.OnThisThread, bytes) ?? throw new AssertFailedException("not read as a metafile");

    private static IEnumerable<LayoutMark> Marks(LayoutTree tree) => tree.Root.SelfAndDescendants().SelectMany(piece => piece.Marks.ToArray());

    /// <summary>The picture painted at its own size, onto nothing: what each pixel comes out as.</summary>
    private static SKBitmap Painted((LayoutTree Tree, double Width, double Height) laid)
    {
        using var painted = AvaloniaPainter.Painted(laid.Tree.Root, new LayoutRect(0, 0, laid.Width, laid.Height), 1, Brushes.Black, null)
                            ?? throw new AssertFailedException("nothing painted");
        return SKBitmap.FromImage(AvaloniaPicture.Of(painted).Image);
    }

    [TestMethod]
    public void AnEnhancedMetafile_IsAsLargeAsItsFrameSays()
    {
        var (_, width, height) = Laid(new Emf().Bytes(96, 48));

        Assert.AreEqual(96, width, 0.1, "an inch across, at 96 to the inch");
        Assert.AreEqual(48, height, 0.1);
    }

    [TestMethod]
    public void ARectangle_IsFilledWithTheBrush_AndOutlinedWithThePen_SelectedBeforeIt()
    {
        var (tree, _, _) = Laid(new Emf().Brush(0x4A7EBB).Pen(2, 0x000000).Rectangle(10, 10, 40, 30).Bytes(96, 48));

        var shape = Marks(tree).OfType<GeometryMark>().Single();
        Assert.AreEqual(10, shape.Covers.X, 1.5, "where it is, the pen's width about its edge");
        Assert.AreEqual(30, shape.Shape.Bounds.Width, 0.1);
        Assert.IsNotNull(shape.Fill, "filled with the brush");
        Assert.AreEqual(2, shape.Stroke?.Thickness ?? 0, 0.01, "outlined with the pen, two units wide");
    }

    [TestMethod]
    public void WhatASaveKeeps_ItsRestorePutsBack()
    {
        var bytes = new Emf().NoPen().Brush(0xFF0000).Save().Brush(0x00FF00).Rectangle(0, 0, 20, 20).Restore().Rectangle(30, 0, 50, 20).Bytes(96, 48);
        using var pixels = Painted(Laid(bytes));

        Assert.AreEqual(new SKColor(0x00, 0xFF, 0x00), pixels.GetPixel(10, 10), "the first in the brush selected after the save");
        Assert.AreEqual(new SKColor(0xFF, 0x00, 0x00), pixels.GetPixel(40, 10), "the second in the one the restore put back");
    }

    [TestMethod]
    public void ACosmeticPen_IsAPixelOfTheScreenWide_WhateverDeviceTheMetafileWasWrittenFor()
    {
        var (tree, _, _) = Laid(new Emf().Pen(0, 0x000000).Line(0, 10, 90, 10).Bytes(96, 48));

        var line = Marks(tree).OfType<GeometryMark>().Single();
        Assert.AreEqual(1, line.Stroke?.Thickness ?? 0, 0.01);
    }

    [TestMethod]
    public void Words_AreSetCharacterByCharacter_WhereTheirAdvancesPutThem()
    {
        // Baseline at the point given; the second character twenty units on from the first, whatever the face's own advance.
        var (tree, _, _) = Laid(new Emf().TextAlign(24).Words(10, 30, "AB", 20, 9).Bytes(96, 48));

        var letters = Marks(tree).OfType<TextMark>().ToList();
        Assert.AreEqual(2, letters.Count, "each character set on its own");
        Assert.AreEqual(10, letters[0].At.X, 0.5);
        Assert.AreEqual(30, letters[1].At.X, 0.5, "the second where its advance puts it");
        Assert.AreEqual(30, letters[0].At.Y + letters[0].Glyphs.Baseline, 0.5, "on the baseline given");
    }

    [TestMethod]
    public void AMaskAndItsPicture_AreDrawnAsOne_LeavingThePageWhereTheyLeaveIt()
    {
        // The mask: black where the picture is, white elsewhere, and-ed in; then the picture, black elsewhere, or-ed in.
        string[] mask = ["1001", "1001"];
        string[] picture = ["0110", "0110"];
        const uint SourceAnd = 0x008800C6, SourceOr = 0x00EE0086;
        var bytes = new Emf().Bits(0, 0, mask, SourceAnd).Bits(0, 0, picture, SourceOr).Bytes(4, 2);
        using var pixels = Painted(Laid(bytes));

        Assert.AreEqual(0, pixels.GetPixel(0, 0).Alpha, "where the mask leaves the page, nothing is drawn: the page shows");
        Assert.AreEqual(new SKColor(0xFF, 0xFF, 0xFF), pixels.GetPixel(1, 0), "where the mask cuts in, the picture is drawn: white here");
    }

    [TestMethod]
    public void EmfPlus_DrawsInsteadOfTheRecordsStandingForIt_UntilItHandsTheDeviceBack()
    {
        // A dual header; a rectangle filled in red by EMF+; GDI's rectangle standing for it; the device handed back; a rectangle of GDI's own.
        var header = Emf.PlusRecord(0x4001, 1, unchecked((int)0xDBC01002), 1, 96, 96);
        var fill = Emf.PlusRecord(0x400A, 0x8000, unchecked((int)0xFFFF0000), 1, BitConverter.SingleToInt32Bits(0), BitConverter.SingleToInt32Bits(0),
                                  BitConverter.SingleToInt32Bits(20), BitConverter.SingleToInt32Bits(20));
        var handBack = Emf.PlusRecord(0x4004, 0);
        var bytes = new Emf().Plus(header, fill).NoPen().Brush(0x0000FF).Rectangle(0, 0, 20, 20).Plus(handBack).Rectangle(40, 0, 60, 20).Bytes(96, 48);

        var shapes = Marks(Laid(bytes).Tree).OfType<GeometryMark>().ToList();
        Assert.AreEqual(2, shapes.Count, "EMF+'s fill, and GDI's rectangle drawn after the hand-back — not the one standing for EMF+'s");
        Assert.AreEqual(40, shapes[1].Covers.X, 0.5);
    }
}
