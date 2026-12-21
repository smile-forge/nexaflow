using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// A Windows metafile played onto a <see cref="GdiDevice"/>. A placeable one says where it is drawn, in its own units, and how many of them
/// make an inch; one with no such header is as big as the window its records first set, at 1440 units to the inch. Either way its window is
/// mapped onto the picture — where it is drawn is the player's to say, so the records that set a viewport are not the metafile's to change.
/// </summary>
internal sealed class WmfPlayer
{
    private const double DipsPerInch = 96;
    private const int RawUnitsPerInch = 1440;

    private readonly ILayoutMedium _medium;
    private readonly MetafileBytes _bytes;
    private readonly LayoutBuilder _into;
    private readonly int _start;
    private readonly List<GdiObject?> _objects = [];
    private GdiDevice _device = null!;

    private WmfPlayer(ILayoutMedium medium, byte[] bytes, int start)
    {
        _medium = medium;
        _bytes = new MetafileBytes(bytes);
        _into = new LayoutBuilder(medium);
        _start = start;
    }

    /// <summary>Whether <paramref name="bytes"/> open as a Windows metafile does: placeable, by its key; or by its header, nine words long.</summary>
    public static bool Names(ReadOnlySpan<byte> bytes) =>
        (bytes.Length > 40 && BitConverter.ToUInt32(bytes) == 0x9AC6CDD7)
        || (bytes.Length >= 18 && BitConverter.ToUInt16(bytes) is 1 or 2 && BitConverter.ToUInt16(bytes[2..]) == 9);

    /// <summary>
    /// The metafile laid, and its size in device-independent pixels; null where nothing says how big it is. One with no placeable header is as
    /// big as <paramref name="played"/> says, where it is written into RTF with a size in hundredths of a millimetre for a mode that scales.
    /// </summary>
    public static (LayoutTree Tree, double Width, double Height)? Laid(ILayoutMedium medium, byte[] bytes, PictureMetafile? played = null)
    {
        if (!Names(bytes)) return null;

        var placeable = BitConverter.ToUInt32(bytes) == 0x9AC6CDD7;
        return new WmfPlayer(medium, bytes, placeable ? 22 : 0).Lay(placeable, placeable ? null : played);
    }

    private (LayoutTree Tree, double Width, double Height)? Lay(bool placeable, PictureMetafile? played)
    {
        var bytes = _bytes;
        LayoutRect window;
        double width, height;
        if (placeable)
        {
            var (left, top, right, bottom) = (bytes.I16(6), bytes.I16(8), bytes.I16(10), bytes.I16(12));
            window = new LayoutRect(left, top, right - left, bottom - top);
            var perInch = Math.Max(1, (int)bytes.U16(14));
            (width, height) = (Math.Abs(window.Width) / perInch * DipsPerInch, Math.Abs(window.Height) / perInch * DipsPerInch);
        }
        else if (FirstWindow() is { } first)
        {
            window = first;
            (width, height) = played is { Mapping: GdiDevice.MapIsotropic or GdiDevice.MapAnisotropic, Width: > 0, Height: > 0 }
                ? (played.Width / 2540.0 * DipsPerInch, played.Height / 2540.0 * DipsPerInch)
                : (Math.Abs(window.Width) / RawUnitsPerInch * DipsPerInch, Math.Abs(window.Height) / RawUnitsPerInch * DipsPerInch);
        }
        else return null;
        if (width <= 0 || height <= 0 || width > 100_000 || height > 100_000) return null;

        var whole = new LayoutRect(0, 0, width, height);
        _device = new GdiDevice(_medium, _into, LayoutMatrix.Identity, whole, (DipsPerInch / 25.4, DipsPerInch / 25.4));
        _device.MapMode(GdiDevice.MapAnisotropic);
        _device.WindowOrigin(window.X, window.Y);
        _device.WindowExtent(window.Width, window.Height);
        _device.ViewportExtent(width, height);

        var objects = bytes.U16(_start + 10);
        for (var index = 0; index < objects; index++) _objects.Add(null);

        _into.Open("wmf-picture", stops: LayoutStops.None, paints: new LayoutPaint(Clip: _medium.Rectangle(whole)));
        Play();
        _device.Flush();
        _into.Covers(whole);
        _into.Close();

        return (_into.Seal(), width, height);
    }

    /// <summary>The records, from where its header ends: each its length in words, its function, then what it is given.</summary>
    private IEnumerable<(int Function, int At, int Size)> Records()
    {
        var bytes = _bytes;
        for (var at = _start + (bytes.U16(_start + 2) * 2); bytes.Has(at, 6);)
        {
            var size = (long)bytes.U32(at) * 2;
            var function = bytes.U16(at + 4);
            if (size < 6 || size > bytes.Length - at || function == 0) yield break;

            yield return (function, at, (int)size);
            at += (int)size;
        }
    }

    /// <summary>The window a metafile with no placeable header first sets — its origin, if set before it, and its extent.</summary>
    private LayoutRect? FirstWindow()
    {
        var origin = new LayoutPoint(0, 0);
        foreach (var (function, at, _) in Records())
        {
            if (function == 0x020B) origin = new LayoutPoint(_bytes.I16(at + 8), _bytes.I16(at + 6));
            if (function == 0x020C) return new LayoutRect(origin.X, origin.Y, _bytes.I16(at + 8), _bytes.I16(at + 6));
        }

        return null;
    }

    private void Play()
    {
        var bytes = _bytes;
        var device = _device;
        foreach (var (function, at, size) in Records())
        {
            var p = at + 6;
            switch (function)
            {
                case 0x001E: device.Save(); break;
                case 0x0102: device.BackMode(bytes.I16(p)); break;
                case 0x0103: device.MapMode(bytes.I16(p) == GdiDevice.MapIsotropic ? GdiDevice.MapIsotropic : GdiDevice.MapAnisotropic); break;
                case 0x0106: device.FillMode(bytes.I16(p)); break;
                case 0x0127: device.Restore(bytes.I16(p)); break;
                case 0x012C: if (Object(bytes.U16(p)) is GdiRegion clip) device.SelectClipRegion(GdiDevice.RegionCopy, clip.Boxes, logical: true); break;
                case 0x012D: Selected(bytes.U16(p)); break;
                case 0x012E: device.TextAlign(bytes.U16(p)); break;
                case 0x012A: if (Object(bytes.U16(p)) is GdiRegion inverted) device.InvertRegion(inverted.Boxes, logical: true); break;
                case 0x012B: if (Object(bytes.U16(p)) is GdiRegion painted) device.FillRegion(painted.Boxes, Brush, logical: true); break;
                case 0x01F0: Deleted(bytes.U16(p)); break;
                case 0x0201: device.BackColour(bytes.U32(p) & 0xFFFFFF); break;
                case 0x0209: device.TextColour(bytes.U32(p) & 0xFFFFFF); break;
                case 0x020B: device.WindowOrigin(bytes.I16(p + 2), bytes.I16(p)); break;
                case 0x020C: device.WindowExtent(bytes.I16(p + 2), bytes.I16(p)); break;
                case 0x020F: device.OffsetWindowOrigin(bytes.I16(p + 2), bytes.I16(p)); break;
                case 0x0213: device.LineTo(Point(p)); break;
                case 0x0214: device.MoveTo(Point(p)); break;
                case 0x0220: device.OffsetClip(bytes.I16(p + 2), bytes.I16(p)); break;
                case 0x0228:
                    if (Object(bytes.U16(p)) is GdiRegion filled && Object(bytes.U16(p + 2)) is GdiBrush filling)
                        device.FillRegion(filled.Boxes, filling, logical: true);
                    break;
                case 0x0429:
                    if (Object(bytes.U16(p)) is GdiRegion framed && Object(bytes.U16(p + 2)) is GdiBrush framing)
                        device.FrameRegion(framed.Boxes, framing, bytes.I16(p + 6), bytes.I16(p + 4), logical: true);
                    break;
                case 0x02FA: Made(new GdiPen(bytes.U16(p), bytes.I16(p + 2), bytes.U32(p + 6) & 0xFFFFFF, Geometric: false)); break;
                case 0x02FB: Made(Font(p, size - 6)); break;
                case 0x02FC: Made(BrushOf(bytes.U16(p), bytes.U32(p + 2) & 0xFFFFFF, bytes.U16(p + 6))); break;
                case 0x0142: Made(PatternBrush(p, size - 6)); break;
                case 0x00F7: Made(GdiKept.Instance); break;
                case 0x06FF: Made(Region(p)); break;
                case 0x0410: device.ScaleWindowExtent(bytes.I16(p + 6), bytes.I16(p + 4), bytes.I16(p + 2), bytes.I16(p)); break;
                case 0x0415: device.ExcludeClip(Box(p)); break;
                case 0x0416: device.IntersectClip(Box(p)); break;
                case 0x0418: device.Ellipse(Box(p)); break;
                case 0x041B: device.Rectangle(Box(p)); break;
                case 0x041F: device.FillRegion([new LayoutRect(bytes.I16(p + 6), bytes.I16(p + 4), 1, 1)], new GdiBrush(GdiBrush.Solid, bytes.U32(p) & 0xFFFFFF, 0), logical: true); break;
                case 0x061C: device.RoundRectangle(Box(p + 4), bytes.I16(p + 2), bytes.I16(p)); break;
                case 0x061D: PatternBlit(p); break;
                case 0x0817: device.Arc(Box(p + 8), Point(p + 4), Point(p), ArcKind.Arc); break;
                case 0x081A: device.Arc(Box(p + 8), Point(p + 4), Point(p), ArcKind.Pie); break;
                case 0x0830: device.Arc(Box(p + 8), Point(p + 4), Point(p), ArcKind.Chord); break;
                case 0x0324: device.Polygon(Points(p + 2, bytes.I16(p))); break;
                case 0x0325: device.Polyline(Points(p + 2, bytes.I16(p))); break;
                case 0x0538: device.PolyPolygon(Polys(p)); break;
                case 0x0521: TextOut(p); break;
                case 0x0A32: ExtTextOut(p, size - 6); break;
                case 0x0940: DibBlit(p, size, stretched: false, bare: size == ((function >> 8) + 3) * 2); break;
                case 0x0B41: DibBlit(p, size, stretched: true, bare: size == ((function >> 8) + 3) * 2); break;
                case 0x0F43: StretchDib(p, size - 6); break;
            }
        }
    }

    // ── Objects ─────────────────────────────────────────────────────────────

    private GdiBrush _brush = GdiBrush.White;

    /// <summary>The brush selected.</summary>
    private GdiBrush Brush => _brush;

    /// <summary>An object made: put in the lowest slot no object holds, as GDI numbers them.</summary>
    private void Made(GdiObject made)
    {
        var free = _objects.IndexOf(null);
        if (free < 0)
        {
            free = _objects.Count;
            _objects.Add(null);
        }

        _objects[free] = made;
    }

    private void Deleted(int index)
    {
        if (index < _objects.Count) _objects[index] = null;
    }

    private GdiObject? Object(int index) => index < _objects.Count ? _objects[index] : null;

    /// <summary>An object selected into the device — a region selects nothing — and the brush kept, for what paints a region with it.</summary>
    private void Selected(int index)
    {
        if (Object(index) is not { } chosen || chosen is GdiRegion) return;

        if (chosen is GdiBrush brush) _brush = brush;
        _device.Select(chosen);
    }

    private static GdiBrush BrushOf(int style, uint colour, int hatch) => style switch
    {
        0 => new GdiBrush(GdiBrush.Solid, colour, 0),
        2 => new GdiBrush(GdiBrush.Hatched, colour, hatch),
        _ => new GdiBrush(GdiBrush.None, 0, 0),
    };

    /// <summary>A pattern brush made from a bitmap packed after its style and how its colours are used.</summary>
    private GdiBrush PatternBrush(int at, int length)
    {
        var (info, bits) = DeviceBitmaps.Parted(_bytes.Slice(at + 4, length - 4));
        var (across, down) = DeviceBitmaps.Size(info);
        return DeviceBitmaps.Picture(_medium, info, bits, alpha: false) is { } pattern
            ? new GdiBrush(GdiBrush.Patterned, 0, 0, pattern, across, down)
            : new GdiBrush(GdiBrush.Solid, 0, 0);
    }

    private GdiFont Font(int at, int length)
    {
        var bytes = _bytes;
        return new GdiFont(bytes.I16(at), bytes.I16(at + 4), bytes.I16(at + 8), bytes.U8(at + 10) != 0, bytes.U8(at + 11) != 0,
                           bytes.U8(at + 12) != 0, bytes.Named(at + 18, Math.Clamp(length - 18, 0, 32), wide: false), bytes.U8(at + 13));
    }

    /// <summary>A region as scans: bands of rows, each with the spans across it that are inside.</summary>
    private GdiRegion Region(int at)
    {
        var bytes = _bytes;
        var scans = bytes.I16(at + 10);
        var boxes = new List<LayoutRect>();
        var scan = at + 22;
        for (var index = 0; index < scans && bytes.Has(scan, 6); index++)
        {
            var count = bytes.U16(scan);
            var (top, bottom) = (bytes.I16(scan + 2), bytes.I16(scan + 4));
            for (var span = 0; span + 1 < count; span += 2)
            {
                var (left, right) = (bytes.I16(scan + 6 + (span * 2)), bytes.I16(scan + 8 + (span * 2)));
                boxes.Add(new LayoutRect(left, top, right - left, bottom - top));
            }

            scan += 8 + (count * 2);
        }

        return new GdiRegion(boxes);
    }

    // ── Geometry ────────────────────────────────────────────────────────────

    /// <summary>A point as a Windows metafile writes one: y first, then x.</summary>
    private LayoutPoint Point(int at) => new(_bytes.I16(at + 2), _bytes.I16(at));

    /// <summary>A rectangle as a Windows metafile writes one: bottom, right, top, left.</summary>
    private LayoutRect Box(int at)
    {
        var bytes = _bytes;
        var (bottom, right, top, left) = (bytes.I16(at), bytes.I16(at + 2), bytes.I16(at + 4), bytes.I16(at + 6));
        return new LayoutRect(left, top, right - left, bottom - top);
    }

    private LayoutPoint[] Points(int at, int count)
    {
        count = Math.Clamp(count, 0, Math.Max(0, (_bytes.Length - at) / 4));
        var points = new LayoutPoint[count];
        for (var index = 0; index < count; index++) points[index] = new LayoutPoint(_bytes.I16(at + (index * 4)), _bytes.I16(at + (index * 4) + 2));
        return points;
    }

    private List<IReadOnlyList<LayoutPoint>> Polys(int at)
    {
        var count = Math.Clamp((int)_bytes.U16(at), 0, Math.Max(0, (_bytes.Length - at) / 2));
        var polys = new List<IReadOnlyList<LayoutPoint>>(count);
        var next = at + 2 + (count * 2);
        for (var index = 0; index < count; index++)
        {
            var points = Points(next, _bytes.U16(at + 2 + (index * 2)));
            polys.Add(points);
            next += points.Length * 4;
        }

        return polys;
    }

    // ── Words ───────────────────────────────────────────────────────────────

    private void TextOut(int at)
    {
        var count = Math.Max(0, (int)_bytes.I16(at));
        var said = _bytes.Said(at + 2, count, _device.Font.Charset);
        var after = at + 2 + ((count + 1) / 2 * 2);
        _device.Text(Point(after), said, null, 0, null);
    }

    /// <summary>Words where they are put, with the rectangle they are cut to or set on where the options say one follows, and their advances.</summary>
    private void ExtTextOut(int at, int length)
    {
        var bytes = _bytes;
        var reference = Point(at);
        var count = Math.Max(0, (int)bytes.I16(at + 4));
        var options = bytes.U16(at + 6);
        LayoutRect? box = null;
        var text = at + 8;
        if ((options & (GdiDevice.OptionOpaque | GdiDevice.OptionClipped)) != 0)
        {
            var (left, top, right, bottom) = (bytes.I16(text), bytes.I16(text + 2), bytes.I16(text + 4), bytes.I16(text + 6));
            box = new LayoutRect(left, top, right - left, bottom - top);
            text += 8;
        }

        var said = bytes.Said(text, count, _device.Font.Charset);
        var dx = text + ((count + 1) / 2 * 2);
        double[]? advances = null;
        if (count > 0 && dx + (count * 2) <= at + length)
        {
            advances = new double[count];
            for (var index = 0; index < count; index++) advances[index] = bytes.I16(dx + (index * 2));
        }

        _device.Text(reference, said, advances, options, box);
    }

    // ── Bitmaps ─────────────────────────────────────────────────────────────

    /// <summary>A rectangle filled by a raster operation with the brush alone: its operation, then height, width, y and x.</summary>
    private void PatternBlit(int at)
    {
        var bytes = _bytes;
        var box = new LayoutRect(bytes.I16(at + 10), bytes.I16(at + 8), bytes.I16(at + 6), bytes.I16(at + 4));
        _device.Raster(box, null, default, bytes.U32(at));
    }

    /// <summary>
    /// A bit-block transfer of a bitmap packed after its place — the operation, the source's corner (and, stretched, its size), the
    /// destination — or, where the record is too short to hold one, of the brush alone, with a word to spare among its fields.
    /// </summary>
    private void DibBlit(int at, int size, bool stretched, bool bare)
    {
        var bytes = _bytes;
        var operation = bytes.U32(at);
        var field = at + 4;
        int Next() => bytes.I16((field += 2) - 2);

        int sourceHeight = 0, sourceWidth = 0;
        if (stretched) (sourceHeight, sourceWidth) = (Next(), Next());
        var (y, x) = (Next(), Next());
        if (bare) Next();
        var (height, width) = (Next(), Next());
        var (yDest, xDest) = (Next(), Next());
        if (!stretched) (sourceWidth, sourceHeight) = (width, height);

        var destination = new LayoutRect(xDest, yDest, width, height);
        if (bare)
        {
            _device.Raster(destination, null, default, operation);
            return;
        }

        var (info, bits) = DeviceBitmaps.Parted(bytes.Slice(field, at - 6 + size - field));
        Bitmap(destination, info, bits, new LayoutRect(x, y, sourceWidth, sourceHeight), operation);
    }

    /// <summary>A bitmap stretched onto the device: operation, how its colours are used, the source's size and corner, the destination, the bitmap.</summary>
    private void StretchDib(int at, int length)
    {
        var bytes = _bytes;
        var operation = bytes.U32(at);
        var (sourceHeight, sourceWidth, y, x) = (bytes.I16(at + 6), bytes.I16(at + 8), bytes.I16(at + 10), bytes.I16(at + 12));
        var (height, width, yDest, xDest) = (bytes.I16(at + 14), bytes.I16(at + 16), bytes.I16(at + 18), bytes.I16(at + 20));
        var (info, bits) = DeviceBitmaps.Parted(bytes.Slice(at + 22, length - 22));
        Bitmap(new LayoutRect(xDest, yDest, width, height), info, bits, new LayoutRect(x, y, sourceWidth, sourceHeight), operation);
    }

    private void Bitmap(LayoutRect destination, byte[] info, byte[] bits, LayoutRect source, uint operation) =>
        _device.Bitmap(destination, info, bits, DeviceBitmaps.Source(info, (int)source.X, (int)source.Y, (int)source.Width, (int)source.Height), operation);
}
