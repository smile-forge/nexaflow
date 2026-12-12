using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;
using Nexaflow.Markdown.Prose;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Layout.Odt;

public sealed partial class OdtBuilder
{
    /// <summary>
    /// A frame or a shape met among a paragraph's words: standing in the line as a letter does, for one anchored as a character; otherwise
    /// anchored to the paragraph or its line, placed from there and kept clear of by the lines as its wrap says — or to the page, placed on the
    /// page the paragraph lands on.
    /// </summary>
    private void Framed(ContentPart part, OdtElementNode element, OdtRunLook look, List<Run> runs, List<Anchored> anchored, double width)
    {
        var frame = element.Worked as OdtFrameLook ?? new OdtFrameLook();
        var (tree, wide, tall) = Frame(part, element, frame, width);
        var k = K;

        if (frame.Anchor == OdtAnchor.AsCharacter)
        {
            var baseline = frame.VerticalPosition switch
            {
                "middle" or "center" => (tall / 2) + (Size(look) * 0.3),
                "bottom" => Size(look) * 0.8,
                // How far its top stands below the line's baseline — above it, as a formula's usually does, where that is less than nought.
                "from-top" => -frame.Y * k,
                _ => tall,
            };

            runs.Add(new Run(RunKind.Inset, string.Empty, part, look, Maps: false) { Inset = tree, InsetWidth = wide, InsetHeight = tall, InsetBaseline = baseline });
            return;
        }

        var onPage = frame.Anchor == OdtAnchor.Page || frame.VerticalRelation.StartsWith("page", StringComparison.Ordinal);
        var page = Document.Sheet.FirstMaster?.Page ?? OdtPageLook.Usual;
        var across = onPage && frame.HorizontalRelation.StartsWith("page", StringComparison.Ordinal) ? page.Width * k : width;
        var from = onPage && frame.HorizontalRelation == "page-content" ? page.Box.MarginLeft * k : 0;
        var down = onPage ? page.Height * k : 0;
        var fromTop = onPage && frame.VerticalRelation == "page-content" ? page.Box.MarginTop * k : 0;

        var x = from + frame.HorizontalPosition switch
        {
            "left" or "inside" => frame.Box.MarginLeft * k,
            "right" or "outside" => across - wide - (frame.Box.MarginRight * k),
            "center" => (across - wide) / 2,
            _ => frame.X * k,
        };

        var y = fromTop + frame.VerticalPosition switch
        {
            "top" => 0,
            "middle" or "center" when onPage => (down - tall) / 2,
            "bottom" when onPage => down - tall,
            _ => frame.Y * k,
        };

        var drift = new OdtFloat(tree, x, y, wide, tall, onPage, frame.Behind, frame.AnchorPage);

        // Anchored to the line it stands in, it goes where that line goes; to the paragraph, it is placed from the paragraph's top.
        if (onPage || frame.Anchor == OdtAnchor.Character)
            runs.Add(new Run(RunKind.Inset, string.Empty, part, look, Maps: false) { Inset = Empty(part), Floats = [drift] });
        else
            anchored.Add(new Anchored(drift, frame.Wrap));
    }

    /// <summary>A box of no size standing for <paramref name="part"/> in its line — where the caret can stand either side of a frame anchored there.</summary>
    private LayoutTree Empty(ContentPart part)
    {
        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Frame, part, stops: LayoutStops.None);
        into.Close();

        return into.Seal();
    }

    /// <summary>
    /// What a frame or a shape draws, at its size: a picture fitted to it, a text box's blocks, a shape's outline filled and stroked with its
    /// words in it — inside its box's borders and padding, on its wash.
    /// </summary>
    private (LayoutTree Tree, double Width, double Height) Frame(ContentPart part, OdtElementNode element, OdtFrameLook look, double room)
    {
        var k = K;
        var box = look.Box;
        var across = box.Across * k;
        var down = box.Down * k;

        var width = look.Width is { } w ? w * k : look.RelativeWidth is { } rw ? room * rw : room;
        var height = look.Height is { } h ? h * k : look.RelativeHeight is { } rh ? room * rh : look.MinHeight * k;

        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Frame, part, stops: LayoutStops.None);

        var inner = new LayoutRect(((box.BorderLeft?.Width ?? 0) + box.PaddingLeft) * k, ((box.BorderTop?.Width ?? 0) + box.PaddingTop) * k,
                                   Math.Max(width - across, 1), Math.Max(height - down, 1));

        if (element.Is(Draw.Frame))
        {
            var held = Elements(part).ToList();
            // A frame may hold the same thing several ways, the first it can be drawn as first — an object, then a picture standing for it.
            var (image, picture) = held.Where(child => Is(child, Draw.Image)).Select(child => (child, Picture(child))).FirstOrDefault(each => each.Item2 is not null);
            var text = held.FirstOrDefault(child => Is(child, Draw.TextBox));

            if (image is not null && picture is not null)
            {
                if (look.Height is null && look.RelativeHeight is null)
                {
                    height = !double.IsNaN(picture.Width) && picture.Width > 0 ? (width - across) * picture.Height / picture.Width + down : height;
                    inner = new LayoutRect(inner.X, inner.Y, inner.Width, Math.Max(height - down, 1));
                }

                Washed(into, box, width, height, look);
                into.Open(OdtPieceKinds.Picture, image, new LayoutPoint(inner.X, inner.Y));
                into.Draw(new PictureMark(picture, new LayoutRect(0, 0, inner.Width, inner.Height)));
                into.Close();
            }
            else if (text is not null)
            {
                var slices = Blocks(text, inner.Width);
                var content = slices.Sum(slice => slice.Before + slice.Height + slice.After);

                if (look.Height is null) height = Math.Max(height, content + down);
                inner = new LayoutRect(inner.X, inner.Y, inner.Width, Math.Max(height - down, 1));

                Washed(into, box, width, height, look);

                var y = inner.Y + look.VerticalAlign switch
                {
                    "middle" => Math.Max(0, (inner.Height - content) / 2),
                    "bottom" => Math.Max(0, inner.Height - content),
                    _ => 0,
                };

                foreach (var slice in slices)
                {
                    y += slice.Before;
                    into.Graft(slice.Tree, new LayoutPoint(inner.X + slice.X, y));
                    y += slice.Height + slice.After;
                }
            }
            else
            {
                // An object nothing here draws, with no picture standing for it: its frame, empty.
                Washed(into, box, width, height, look);
                foreach (var shape in held.Where(child => OdtNames.Shaped(Element(child).Name)))
                {
                    var (tree, _, _) = Frame(shape, Element(shape), Element(shape).Worked as OdtFrameLook ?? new OdtFrameLook(), inner.Width);
                    into.Graft(tree, new LayoutPoint(inner.X, inner.Y));
                }
            }
        }
        else
        {
            (width, height) = Shape(into, part, element, look, width, height);
        }

        into.Covers(new LayoutRect(0, 0, Math.Max(width, 1), Math.Max(height, 1)));
        into.Close();

        var drawn = into.Seal();
        if (OdtGeometry.Transform(element[Draw.Transform], k) is not { } turn) return (drawn, Math.Max(width, 1), Math.Max(height, 1));

        // A shape turned or moved by its transform is drawn through it, standing where the transform puts it.
        var paint = new LayoutPaint([Medium.Turn(turn)]);
        var reach = LayoutRect.Transform(new LayoutRect(0, 0, Math.Max(width, 1), Math.Max(height, 1)), turn);

        var turned = new LayoutBuilder(Medium);
        turned.Open(OdtPieceKinds.Frame, part, stops: LayoutStops.None, paints: paint);
        turned.Graft(drawn, default);
        turned.Covers(reach);
        turned.Close();

        return (turned.Seal(), Math.Max(reach.Right, 1), Math.Max(reach.Bottom, 1));
    }

    /// <summary>A frame's wash and its borders.</summary>
    private void Washed(LayoutBuilder into, OdtBoxLook box, double width, double height, OdtFrameLook? look = null)
    {
        var rect = new LayoutRect(0, 0, Math.Max(width, 1), Math.Max(height, 1));

        if (look?.Gradient is { } gradient) into.Draw(new WashMark(rect, Graded(gradient, rect, look.Opacity)));
        else if (box.Background is { } wash) into.Draw(new WashMark(rect, Ink(wash)));
        Backdropped(into, box.Backdrop, rect);

        Bordered(into, box, rect);
    }

    /// <summary>
    /// A gradient laid over <paramref name="box"/> as an office suite lays it: a linear one from its start colour to its end along its angle,
    /// counter-clockwise from running down; an axial one from its end colour at either edge to its start in the middle; a round one from its
    /// start colour at the edge to its end at its centre — each holding its outer colour alone over its border.
    /// </summary>
    private LayoutInk Graded(OdtGradient gradient, LayoutRect box, double opacity)
    {
        LayoutColor Coloured(uint colour) => new((byte)Math.Round(255 * Math.Clamp(opacity, 0, 1)), (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour);

        var (start, end) = (Coloured(gradient.Start), Coloured(gradient.End));
        var border = gradient.Border;
        var centre = new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2));

        if (gradient.Kind is "linear" or "axial")
        {
            var turned = gradient.Angle * Math.PI / 180;
            var (across, down) = (Math.Sin(turned), Math.Cos(turned));
            var reach = ((Math.Abs(across) * box.Width) + (Math.Abs(down) * box.Height)) / 2;
            var from = new LayoutPoint(centre.X - (across * reach), centre.Y - (down * reach));
            var to = new LayoutPoint(centre.X + (across * reach), centre.Y + (down * reach));

            // An axial one is its start colour along its middle, its end colour at either edge.
            IReadOnlyList<(LayoutColor, double)> stops = gradient.Kind == "axial"
                ? [(end, 0), (end, border / 2), (start, 0.5), (end, 1 - (border / 2)), (end, 1)]
                : [(start, 0), (start, border), (end, 1)];

            return Medium.LinearGradient(stops, from, to, LayoutMatrix.Identity);
        }

        // Round: from its centre outwards, as far as the farthest corner.
        var middle = new LayoutPoint(box.X + (box.Width * gradient.CentreX), box.Y + (box.Height * gradient.CentreY));
        var farthest = Math.Sqrt(Math.Pow(Math.Max(middle.X - box.X, box.Right - middle.X), 2) + Math.Pow(Math.Max(middle.Y - box.Y, box.Bottom - middle.Y), 2));
        var (radiusX, radiusY) = gradient.Kind is "ellipsoid" or "rectangular"
            ? (farthest * box.Width / Math.Max(Math.Max(box.Width, box.Height), 1), farthest * box.Height / Math.Max(Math.Max(box.Width, box.Height), 1))
            : (farthest, farthest);

        return Medium.RadialGradient([(end, 0), (start, 1 - border), (start, 1)], middle, Math.Max(radiusX, 1), Math.Max(radiusY, 1), middle, LayoutMatrix.Identity);
    }

    /// <summary>
    /// A shape's shadow: its outline again, moved by the shadow's distance, in the shadow's colour — filled where the shape is, else outlined —
    /// drawn before the shape, so the shape stands over it.
    /// </summary>
    private void Shadowed(LayoutBuilder into, LayoutShape outline, OdtShadow shadow, bool filled, LayoutStroke? stroke)
    {
        var ink = Ink(Faded(shadow.Colour, shadow.Opacity));
        var moved = Medium.Transformed(outline, LayoutMatrix.Translation(shadow.X * K, shadow.Y * K));

        into.Draw(filled ? new GeometryMark(moved, ink, null) : new GeometryMark(moved, null, Medium.Stroke(ink, Math.Max(K * 0.75, 0.75))));
    }

    /// <summary>
    /// A picture laid behind <paramref name="area"/> as its box says: tiled from the area's corner at the picture's own size, stretched over it, or
    /// once at its own size where its position puts it — clipped to the area. A picture so small its tiles would be past counting is stretched.
    /// </summary>
    private void Backdropped(LayoutBuilder into, OdtBackdrop? backdrop, LayoutRect area)
    {
        if (backdrop is null || !Document.Pictures.TryGetValue(backdrop.Picture, out var picture) || area.Width <= 0 || area.Height <= 0) return;

        var (wide, tall) = (picture.Width, picture.Height);
        var sized = wide > 0 && tall > 0 && !double.IsNaN(wide) && !double.IsNaN(tall);

        if (backdrop.Tiling == OdtTiling.Stretch || !sized || (backdrop.Tiling == OdtTiling.Repeat && Math.Ceiling(area.Width / wide) * Math.Ceiling(area.Height / tall) > MostTiles))
        {
            into.Draw(new PictureMark(picture, area));
            return;
        }

        into.Open(OdtPieceKinds.Picture, at: new LayoutPoint(area.X, area.Y), stops: LayoutStops.None,
                  paints: new LayoutPaint(Clip: Medium.Rectangle(new LayoutRect(0, 0, area.Width, area.Height))));

        if (backdrop.Tiling == OdtTiling.Once)
        {
            var words = backdrop.Position.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var x = words.Contains("left") ? 0 : words.Contains("right") ? area.Width - wide : (area.Width - wide) / 2;
            var y = words.Contains("top") ? 0 : words.Contains("bottom") ? area.Height - tall : (area.Height - tall) / 2;
            into.Draw(new PictureMark(picture, new LayoutRect(x, y, wide, tall)));
        }
        else
        {
            for (var y = 0.0; y < area.Height; y += tall)
                for (var x = 0.0; x < area.Width; x += wide)
                    into.Draw(new PictureMark(picture, new LayoutRect(x, y, wide, tall)));
        }

        into.Covers(new LayoutRect(0, 0, area.Width, area.Height));
        into.Close();
    }

    /// <summary>The most tiles a picture behind a box is laid in; past it, the picture is stretched over the box instead.</summary>
    private const int MostTiles = 4096;

    /// <summary>The picture an image names, as its host found it — or as written into the document, read from its bytes.</summary>
    private LayoutPicture? Picture(ContentPart image)
    {
        var element = Element(image);

        if (element[Xlink.Href] is { Length: > 0 } named && Document.Pictures.TryGetValue(named, out var found)) return found;
        if (element.Worked is EmbeddedPicture embedded) return Medium.Decoded(embedded, Style.TextSize);

        return null;
    }

    /// <summary>A picture laid at a size, as a tree of its own standing for <paramref name="part"/>.</summary>
    private LayoutTree Pictured(LayoutPicture picture, double width, double height, ContentPart part)
    {
        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Picture, part, stops: LayoutStops.None);
        into.Draw(new PictureMark(picture, new LayoutRect(0, 0, width, height)));
        into.Close();

        return into.Seal();
    }

    // ── Shapes ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A shape drawn at its size: a rectangle, an ellipse, a line, a polyline or polygon, a path, a custom shape's enhanced geometry or a group
    /// of shapes — filled and stroked as its graphic style says, with its words set in it.
    /// </summary>
    private (double Width, double Height) Shape(LayoutBuilder into, ContentPart part, OdtElementNode element, OdtFrameLook look, double width, double height)
    {
        var k = K;
        var fill = look.Fill is { } f ? Ink(Faded(f, look.Opacity)) : null;
        var stroke = look.Stroke is { } line
            ? Medium.Stroke(Ink(line.Colour), Math.Max(line.Width * k, 0.75), line.Style == OdtLine.Dashed ? [4, 2] : default)
            : null;

        LayoutShape? outline = null;

        if (look.Control is { } control)
        {
            Controlled(into, part, control, width, height);
            return (width, height);
        }

        if (element.Is(Draw.Rect))
        {
            var radius = element[Svg.Rx] is { } rx ? (OdtMeasure.Points(rx) ?? 0) * k : 0;
            outline = Medium.Rectangle(new LayoutRect(0, 0, width, height), radius, radius);
        }
        else if (element.Is(Draw.Ellipse) || element.Is(Draw.Circle))
        {
            outline = Medium.Ellipse(new LayoutRect(0, 0, width, height));
        }
        else if (element.Is(Draw.Line))
        {
            var (x1, y1) = (Pt(element[Svg.X1]), Pt(element[Svg.Y1]));
            var (x2, y2) = (Pt(element[Svg.X2]), Pt(element[Svg.Y2]));
            var (left, top) = (Math.Min(x1, x2), Math.Min(y1, y2));

            outline = Medium.Line(new LayoutPoint(x1 - left, y1 - top), new LayoutPoint(x2 - left, y2 - top));
            (width, height) = (Math.Abs(x2 - x1), Math.Abs(y2 - y1));
            fill = null;
            stroke ??= Medium.Stroke(Ink(Black), Math.Max(k * 0.75, 0.75));
        }
        else if (element.Is(Draw.Polyline) || element.Is(Draw.Polygon))
        {
            var view = OdtGeometry.ViewBox(element[Svg.ViewBox]) ?? new LayoutRect(0, 0, width, height);
            outline = OdtGeometry.Points(Medium, element[Draw.Points], view, width, height, closed: element.Is(Draw.Polygon));
            if (element.Is(Draw.Polyline)) fill = null;
        }
        else if (element.Is(Draw.Path))
        {
            var view = OdtGeometry.ViewBox(element[Svg.ViewBox]) ?? new LayoutRect(0, 0, width, height);
            outline = OdtGeometry.Svg(Medium, element[Svg.D], view, width, height);
        }
        else if (element.Is(Draw.CustomShape) && Child(part, Draw.EnhancedGeometry) is { } geometry)
        {
            outline = OdtGeometry.Enhanced(Medium, Element(geometry), width, height);
        }
        else if (element.Is(Draw.G))
        {
            foreach (var shape in Elements(part).Where(child => OdtNames.Shaped(Element(child).Name)))
            {
                var held = Element(shape).Worked as OdtFrameLook ?? new OdtFrameLook();
                var (tree, w, h) = Frame(shape, Element(shape), held, width);
                into.Graft(tree, new LayoutPoint(held.X * k, held.Y * k));
                width = Math.Max(width, (held.X * k) + w);
                height = Math.Max(height, (held.Y * k) + h);
            }

            return (width, height);
        }

        if (look.Gradient is { } gradient && fill is not null) fill = Graded(gradient, new LayoutRect(0, 0, width, height), look.Opacity);

        // A shape neither filled nor outlined draws nothing: a mark with neither is drawn in the ink of the text.
        if (outline is not null && (fill is not null || stroke is not null))
        {
            if (look.Shadow is { } shadow) Shadowed(into, outline, shadow, filled: fill is not null, stroke);
            into.Draw(new GeometryMark(outline, fill, stroke));
        }

        // A shape's own words, set in the middle of it.
        var slices = new List<OdtSlice>();
        foreach (var block in Elements(part))
            if (Is(block, Text.P) || Is(block, Text.H) || Is(block, Text.List)) slices.AddRange(Block(block, Math.Max(width - (look.Box.Across * k), k * 12)));

        if (slices.Count > 0)
        {
            var content = slices.Sum(slice => slice.Before + slice.Height + slice.After);
            var y = Math.Max(0, (height - content) / 2);

            foreach (var slice in slices)
            {
                y += slice.Before;
                into.Graft(slice.Tree, new LayoutPoint(((look.Box.BorderLeft?.Width ?? 0) + look.Box.PaddingLeft) * k + slice.X, y));
                y += slice.Height + slice.After;
            }
        }

        return (width, height);

        double Pt(string? written) => (written is null ? 0 : OdtMeasure.Points(written) ?? 0) * k;
    }

    private static uint Faded(uint argb, double opacity) =>
        opacity >= 1 ? argb : ((uint)Math.Round(((argb >> 24) & 0xFF) * Math.Clamp(opacity, 0, 1)) << 24) | (argb & 0x00FFFFFF);
}
