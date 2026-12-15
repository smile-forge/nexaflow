using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>
/// Something a drawing draws (20.1, 20.4): a shape, a picture, a group of them, a chart, a diagram — each with where it stands in what
/// holds it and what it is called.
/// </summary>
internal abstract record DrawingObject(DrawingTransform? Transform, string? Name, string? Description);

/// <summary>
/// The geometry a shape is drawn in: a preset by its name, or one of its own — and the adjustments it writes; or, for a shape VML writes,
/// VML's own (<paramref name="Vml"/>).
/// </summary>
internal sealed record DrawingShapeGeometry(string? Preset, DrawingGeometryDefinition? Custom, IReadOnlyList<DrawingGuide> Adjusts, VmlGeometry? Vml = null)
{
    public static DrawingShapeGeometry Rectangle { get; } = new("rect", null, []);

    /// <summary>The geometry <paramref name="properties"/> (<c>a:spPr</c>) writes — a rectangle where it writes none.</summary>
    public static DrawingShapeGeometry Of(DocxElement? properties)
    {
        if (properties?.Child(DocxSpaces.A, "prstGeom") is { } preset)
            return new(preset.Attribute("prst") ?? "rect", null, DrawingGeometryDefinition.Listed(preset.Child(DocxSpaces.A, "avLst")));

        if (properties?.Child(DocxSpaces.A, "custGeom") is { } custom)
            return new(null, DrawingGeometryDefinition.Of(custom), []);

        return Rectangle;
    }

    /// <summary>What the geometry is defined as, in DrawingML.</summary>
    public DrawingGeometryDefinition Definition =>
        Custom ?? (Preset is not null ? DrawingGeometry.Preset(Preset) : null) ?? DrawingGeometryDefinition.Rectangle;

    /// <summary>
    /// The outlines the geometry draws <paramref name="width"/> by <paramref name="height"/> from the origin in <paramref name="medium"/>,
    /// each with how it is filled and whether it is stroked — the shape's line <paramref name="lineWidth"/> wide, what a VML formula may read.
    /// </summary>
    public IReadOnlyList<(Layout.LayoutShape Shape, string Fill, bool Stroke)> OutlinesAt(double width, double height, double lineWidth, Layout.ILayoutMedium medium) =>
        Vml is { } vml ? vml.Outlines(width, height, lineWidth, medium) : DrawingGeometry.Outlines(Definition, Adjusts, width, height, medium);

    public bool Equals(DrawingShapeGeometry? other) =>
        other is not null && Preset == other.Preset && Equals(Custom, other.Custom) && Adjusts.SequenceEqual(other.Adjusts) && Equals(Vml, other.Vml);

    public override int GetHashCode() => HashCode.Combine(Preset, Adjusts.Count, Vml);
}

/// <summary>
/// A shape (<c>wps:wsp</c>, <c>dsp:sp</c>, or one VML writes): its geometry, fill, line and effects as written and as its style gives them,
/// and the text it holds — a story of paragraphs (<c>w:txbxContent</c>), DrawingML's own text (<c>a:txBody</c>), or WordArt's
/// (<paramref name="TextPath"/>), drawn bent to its geometry in place of it — set as its body says.
/// </summary>
internal sealed record DrawingShape(DrawingTransform? Transform, string? Name, string? Description, DrawingShapeGeometry Geometry, DrawingFill? Fill,
                                    DrawingLine? Line, DrawingEffects? Effects, DrawingStyleRefs? Style, DrawingTextBody Body, ContentNode? Story,
                                    DocxElement? Text, VmlTextPath? TextPath = null)
    : DrawingObject(Transform, Name, Description)
{
    /// <summary>
    /// The same shape, drawn alike: what its text says is not asked here — the paragraphs of its story are the drawing's own parts, and
    /// whether they read as they did is asked of them.
    /// </summary>
    public bool Equals(DrawingShape? other) =>
        other is not null && Equals(Transform, other.Transform) && Name == other.Name && Description == other.Description && Equals(Geometry, other.Geometry)
        && Equals(Fill, other.Fill) && Equals(Line, other.Line) && Equals(Effects, other.Effects) && Equals(Style, other.Style) && Equals(Body, other.Body)
        && (Story is null) == (other.Story is null) && (Text is null) == (other.Text is null) && Equals(TextPath, other.TextPath);

    public override int GetHashCode() => HashCode.Combine(Transform, Geometry, Fill, Line);
}

/// <summary>A picture (<c>pic:pic</c>): its fill, the geometry it is cut to, and its line and effects.</summary>
internal sealed record DrawingPicture(DrawingTransform? Transform, string? Name, string? Description, DrawingPictureFill Fill, DrawingShapeGeometry Geometry,
                                      DrawingLine? Line, DrawingEffects? Effects)
    : DrawingObject(Transform, Name, Description);

/// <summary>A group (<c>wpg:wgp</c>, <c>wpg:grpSp</c>, a canvas): what it holds, placed in its own space, and the fill its members may take.</summary>
internal sealed record DrawingGroup(DrawingTransform? Transform, string? Name, string? Description, IReadOnlyList<DrawingObject> Members, DrawingFill? Fill)
    : DrawingObject(Transform, Name, Description)
{
    public bool Equals(DrawingGroup? other) =>
        other is not null && Equals(Transform, other.Transform) && Name == other.Name && Members.SequenceEqual(other.Members) && Equals(Fill, other.Fill);

    public override int GetHashCode() => HashCode.Combine(Transform, Members.Count);
}

/// <summary>A chart (<c>c:chart</c>): the part it is written in.</summary>
internal sealed record DrawingChart(DrawingTransform? Transform, string? Name, string? Description, string Part) : DrawingObject(Transform, Name, Description);

/// <summary>A diagram — SmartArt (<c>dgm:relIds</c>): the parts its data, its layout, its style and its colours are written in.</summary>
internal sealed record DrawingDiagram(DrawingTransform? Transform, string? Name, string? Description, string? Data, string? Layout, string? Style, string? Colors)
    : DrawingObject(Transform, Name, Description);

/// <summary>Where a drawing is put, horizontally or vertically (<c>wp:positionH</c>, <c>wp:positionV</c>): from what, and how far or how aligned.</summary>
/// <param name="From">What it is placed from: <c>page</c>, <c>margin</c>, <c>column</c>, <c>character</c>, <c>paragraph</c>, <c>line</c> and the margins.</param>
/// <param name="Align">How it is aligned against that — <c>left</c>, <c>center</c>, <c>right</c>, <c>inside</c>, <c>outside</c>, <c>top</c>, <c>bottom</c> — or null for an offset.</param>
/// <param name="Offset">How far from it, in points.</param>
/// <param name="Percent">How far from it as a share of it (<c>wp14:pctPosHOffset</c>), or null.</param>
internal sealed record DrawingPosition(string From, string? Align, double Offset, double? Percent);

/// <summary>
/// How a drawing stands among the text (20.4.2): on a line as a character does, or floating — placed against the page, a margin, a
/// column or its paragraph, the text kept off it as its wrapping says, in front of the text or behind it, stacked as its order says.
/// </summary>
internal sealed record DrawingPlacement(bool Inline, double Width, double Height, (double Left, double Top, double Right, double Bottom) EffectExtent,
                                        (double Top, double Bottom, double Left, double Right) Distance, string Wrap, string WrapSide,
                                        IReadOnlyList<(double X, double Y)>? WrapPolygon, bool Behind, long Order, bool AllowOverlap, bool LayoutInCell,
                                        DrawingPosition? Horizontal, DrawingPosition? Vertical, bool Hidden)
{
    public bool Equals(DrawingPlacement? other) =>
        other is not null && Inline == other.Inline && Width == other.Width && Height == other.Height && EffectExtent == other.EffectExtent
        && Distance == other.Distance && Wrap == other.Wrap && WrapSide == other.WrapSide && Behind == other.Behind && Order == other.Order
        && AllowOverlap == other.AllowOverlap && LayoutInCell == other.LayoutInCell && Equals(Horizontal, other.Horizontal)
        && Equals(Vertical, other.Vertical) && Hidden == other.Hidden
        && (WrapPolygon is null ? other.WrapPolygon is null : other.WrapPolygon is not null && WrapPolygon.SequenceEqual(other.WrapPolygon));

    public override int GetHashCode() => HashCode.Combine(Inline, Width, Height, Wrap, Order);
}

/// <summary>
/// A drawing (<c>w:drawing</c>, or one VML writes: <c>w:pict</c>, <c>w:object</c>) as worked out: how it stands among the text, what it
/// draws, and the pictures its parts name, each found where the document keeps it (<see cref="DocxDrawings"/>).
/// </summary>
internal sealed class DocxDrawing : DocxElement, IDocxWorkedOut
{
    public DocxDrawing(DocxElement element, DrawingPlacement placement, DrawingObject? graphic, IReadOnlyDictionary<string, LayoutPicture> pictures)
        : base(element)
    {
        Placement = placement;
        Graphic = graphic;
        Pictures = pictures;
    }

    public DrawingPlacement Placement { get; }

    /// <summary>What it draws, or null for what this reader does not know how to read.</summary>
    public DrawingObject? Graphic { get; }

    /// <summary>The pictures its parts name, by the id of the relationship naming each.</summary>
    public IReadOnlyDictionary<string, LayoutPicture> Pictures { get; }

    public object WorkedOut => new DrawnFacts(Placement, Graphic, string.Join('|', Pictures.Keys.Order()));

    /// <summary>What a drawing comes to, compared by value: where it stands, what it draws, and which pictures it found.</summary>
    private sealed record DrawnFacts(DrawingPlacement Placement, DrawingObject? Graphic, string Pictures);

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxDrawing(new DocxElement(shape, Space, Local, Attributes, Ignored), Placement, Graphic, Pictures);
}

/// <summary>
/// What each drawing of a document draws, and how it stands among the text (<see cref="DocxDrawing"/>): read from its DrawingML, or from
/// its VML into what DrawingML draws (<see cref="VmlReader"/>), its pictures found where the document keeps them — <paramref name="pictures"/> answers a picture's name relative to the folder the package
/// was unpacked in, <c>word/media/image1.png</c>.
/// </summary>
internal sealed class DocxDrawings(Func<string, LayoutPicture?>? pictures, StageMemory? memory = null) : IAstStage
{
    public string Name => "docx:drawings";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var parts = document.Children;
        ContentNode[]? made = null;
        (_document, _shapeTypes) = (document, null);

        for (var at = 0; at < parts.Count; at++)
        {
            if (DocxParts.NameOf(parts[at]) is not { } name) continue;

            var relationships = document.Facts.RelationshipsOf(name);
            var part = parts[at];
            var unfound = _unfound;
            var read = DocxKeeping.Part(memory, typeof(DocxDrawings), part, (relationships, pictures),
                () => AstRewrite.Each(part, node => this.Drawing(node, relationships),
                    block => this.Recalled(block, relationships),
                    (block, made) => this.Kept(block, made, relationships)),
                keeps: () => _unfound == unfound);

            if (ReferenceEquals(read, parts[at])) continue;

            made ??= [.. parts];
            made[at] = read;
        }

        return made is null ? tree : document.With(made);
    }

    /// <summary>What a piece of a part comes to: a drawing, or a VML picture or object, read as one — anything else as it is.</summary>
    private ContentNode Drawing(ContentNode node, DocxRelationships relationships) => node switch
    {
        DocxDrawing => node,
        DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "drawing" } drawing => Drawn(drawing, relationships),
        DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "pict" or "object" } vml => VmlDrawn(vml, relationships),
        _ => node,
    };

    /// <summary>
    /// The document with every drawing read, told what changed in it since the document read last: each part the change reached followed down to
    /// the blocks it reached, and every other as it was read — while the document's facts are the very facts they were.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxDrawings), tree, change, this.Run, (was, made) =>
        {
            if (was is not DocxDocument before || !ReferenceEquals(before.Facts, document.Facts)) return null;

            (_document, _shapeTypes) = (document, null);
            var parts = SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (_, part, stood, _, within) =>
            {
                if (DocxParts.NameOf(part) is not { } name) return part;

                var relationships = document.Facts.RelationshipsOf(name);
                var unfound = _unfound;

                // A block followed down to is kept only where no picture it asks for went unfound while the part was read.
                void Keep(ContentNode block, ContentNode drawn)
                {
                    if (_unfound == unfound) memory.Keep(typeof(DocxDrawings), block, new DrawnAs(relationships, pictures, drawn));
                }

                return DocxKeeping.Followed(memory, typeof(DocxDrawings), part, stood, within, (relationships, pictures),
                    drawn => AstRewrite.Each(part, stood!, drawn, within!, node => this.Drawing(node, relationships), block => this.Recalled(block, relationships), Keep),
                    () => AstRewrite.Each(part, node => this.Drawing(node, relationships), block => this.Recalled(block, relationships), (block, drawn) => this.Kept(block, drawn, relationships)),
                    keeps: () => _unfound == unfound);
            });

            return parts is { } followedParts ? new StagedTree(document.With(followedParts), change.From(made)) : null;
        });
    }

    /// <summary>
    /// What every drawing in <paramref name="block"/> came to, kept for the same block with the same relationships and the same place pictures
    /// are found in — or null, the block to be worked over now, counting from here the pictures not found in it.
    /// </summary>
    private ContentNode? Recalled(ContentNode block, DocxRelationships relationships)
    {
        if (memory?.Recalled<DrawnAs>(typeof(DocxDrawings), block) is { } kept && ReferenceEquals(kept.Relationships, relationships)
            && ReferenceEquals(kept.Pictures, pictures))
            return kept.Made;

        _unfoundBefore = _unfound;
        return null;
    }

    /// <summary>Keeps what every drawing in <paramref name="block"/> came to — where every picture its drawings name was found: one still to arrive is looked for again.</summary>
    private void Kept(ContentNode block, ContentNode made, DocxRelationships relationships)
    {
        if (memory is not null && _unfound == _unfoundBefore) memory.Keep(typeof(DocxDrawings), block, new DrawnAs(relationships, pictures, made));
    }

    /// <summary>How many pictures had been looked for and not found when the block being worked over was begun.</summary>
    private int _unfoundBefore;

    /// <summary>A block's drawings as worked out, and the relationships and the place pictures were found in that they were worked out with.</summary>
    private sealed record DrawnAs(DocxRelationships Relationships, Func<string, LayoutPicture?>? Pictures, ContentNode Made);

    /// <summary>How many pictures a drawing named were looked for and not found — so a block holding one is not kept as if it were whole.</summary>
    private int _unfound;

    private DocxDrawing Drawn(DocxElement drawing, DocxRelationships relationships)
    {
        var holder = drawing.Child(DocxSpaces.Wp, "inline") ?? drawing.Child(DocxSpaces.Wp, "anchor");
        var placement = Placement(holder);
        var properties = holder?.Child(DocxSpaces.Wp, "docPr");
        var data = holder?.Child(DocxSpaces.A, "graphic")?.Child(DocxSpaces.A, "graphicData");

        var found = new Dictionary<string, LayoutPicture>(StringComparer.Ordinal);
        DrawingObject? graphic = null;
        if (data is not null)
            foreach (var member in data.Elements())
            {
                graphic = Graphic(member, relationships, found, properties?.Attribute("name"), properties?.Attribute("descr"));
                if (graphic is not null) break;
            }

        return new DocxDrawing(drawing, placement with { Hidden = properties?.Attribute("hidden") is "1" or "true" }, graphic, found);
    }

    /// <summary>A drawing VML writes (<c>w:pict</c>, <c>w:object</c>), read into what DrawingML draws (<see cref="VmlReader"/>).</summary>
    private DocxDrawing VmlDrawn(DocxElement holder, DocxRelationships relationships)
    {
        var found = new Dictionary<string, LayoutPicture>(StringComparer.Ordinal);
        var (placement, graphic) = new VmlReader(id => ShapeType(holder, id), id => Find(id, relationships, found)).Read(holder);
        return new DocxDrawing(holder, placement, graphic, found);
    }

    /// <summary>The document the drawings being worked out are in.</summary>
    private DocxDocument? _document;

    /// <summary>The shape types the document writes, by id — gathered the first time a shape names one its own drawing does not write.</summary>
    private Dictionary<string, DocxElement>? _shapeTypes;

    /// <summary>
    /// The shape type (<c>v:shapetype</c>) <paramref name="id"/> names: written in <paramref name="holder"/>, or anywhere in the document — Word
    /// writes each once, where it is first used, and every shape after names it from there, from whichever part. What each part writes is kept
    /// for the part, so a part read as it was is not searched again.
    /// </summary>
    private DocxElement? ShapeType(DocxElement holder, string id)
    {
        foreach (var written in holder.Elements(DocxSpaces.V, "shapetype"))
            if (written.Attribute("id") == id) return written;

        if (_shapeTypes is null && _document is not null)
        {
            _shapeTypes = new Dictionary<string, DocxElement>(StringComparer.Ordinal);
            foreach (var part in _document.Children)
            {
                if (memory?.Recalled<ShapeTypesWritten>(typeof(VmlReader), part) is not { } written)
                {
                    written = new ShapeTypesWritten(ShapeTypesIn(part));
                    memory?.Keep(typeof(VmlReader), part, written);
                }

                foreach (var type in written.Types)
                    if (type.Attribute("id") is { } named) _shapeTypes.TryAdd(named, type);
            }
        }

        return _shapeTypes?.GetValueOrDefault(id);
    }

    /// <summary>Every shape type <paramref name="part"/> writes — those in a branch of a choice passed over among them, for a shape outside it may name one.</summary>
    private static List<DocxElement> ShapeTypesIn(ContentNode part)
    {
        var found = new List<DocxElement>();
        var pending = new Stack<ContentNode>();
        pending.Push(part);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node is DocxElement { Space: DocxSpaces.V, Local: "shapetype" } type)
            {
                found.Add(type);
                continue;
            }

            if (node.IsLeaf) continue;

            for (var at = node.Children.Count - 1; at >= 0; at--) pending.Push(node.Children[at]);
        }

        return found;
    }

    /// <summary>The shape types a part writes.</summary>
    private sealed record ShapeTypesWritten(IReadOnlyList<DocxElement> Types);

    private static DrawingPlacement Placement(DocxElement? holder)
    {
        var extent = holder?.Child(DocxSpaces.Wp, "extent");
        var effect = holder?.Child(DocxSpaces.Wp, "effectExtent");
        var inline = holder?.Local != "anchor";

        var (wrap, side, polygon) = ("inline", "bothSides", (IReadOnlyList<(double, double)>?)null);
        if (!inline && holder is not null)
            foreach (var member in holder.Elements())
            {
                if (member.Space != DocxSpaces.Wp || !member.Local.StartsWith("wrap", StringComparison.Ordinal)) continue;

                wrap = member.Local switch
                {
                    "wrapNone" => "none",
                    "wrapSquare" => "square",
                    "wrapTight" => "tight",
                    "wrapThrough" => "through",
                    "wrapTopAndBottom" => "topAndBottom",
                    _ => "none",
                };
                side = member.Attribute("wrapText") ?? "bothSides";

                if (member.Child(DocxSpaces.Wp, "wrapPolygon") is { } outline)
                    polygon = [.. outline.Elements().Where(point => point.Space == DocxSpaces.Wp && point.Local is "start" or "lineTo")
                                     .Select(point => ((DocxValues.Number(point.Attribute("x")) ?? 0) / 21600, (DocxValues.Number(point.Attribute("y")) ?? 0) / 21600))];
                break;
            }

        return new DrawingPlacement(
            inline,
            DocxValues.Emu(extent?.Attribute("cx")) ?? 0,
            DocxValues.Emu(extent?.Attribute("cy")) ?? 0,
            (DocxValues.Emu(effect?.Attribute("l")) ?? 0, DocxValues.Emu(effect?.Attribute("t")) ?? 0, DocxValues.Emu(effect?.Attribute("r")) ?? 0, DocxValues.Emu(effect?.Attribute("b")) ?? 0),
            (DocxValues.Emu(holder?.Attribute("distT")) ?? 0, DocxValues.Emu(holder?.Attribute("distB")) ?? 0,
             DocxValues.Emu(holder?.Attribute("distL")) ?? 0, DocxValues.Emu(holder?.Attribute("distR")) ?? 0),
            wrap, side, polygon,
            holder?.Attribute("behindDoc") is "1" or "true",
            long.TryParse(holder?.Attribute("relativeHeight"), out var order) ? order : 0,
            holder?.Attribute("allowOverlap") is not ("0" or "false"),
            holder?.Attribute("layoutInCell") is not ("0" or "false"),
            Position(holder?.Child(DocxSpaces.Wp, "positionH"), "relativeFrom", DocxSpaces.Wp14, "pctPosHOffset"),
            Position(holder?.Child(DocxSpaces.Wp, "positionV"), "relativeFrom", DocxSpaces.Wp14, "pctPosVOffset"),
            false);
    }

    private static DrawingPosition? Position(DocxElement? position, string from, string percentSpace, string percent)
    {
        if (position is null) return null;

        return new DrawingPosition(
            position.Attribute(from) ?? "page",
            position.Child(DocxSpaces.Wp, "align")?.Content().Trim(),
            DocxValues.Emu(position.Child(DocxSpaces.Wp, "posOffset")?.Content().Trim()) ?? 0,
            DocxValues.Number(position.Child(percentSpace, percent)?.Content().Trim()) / 100000);
    }

    private DrawingObject? Graphic(DocxElement member, DocxRelationships relationships, Dictionary<string, LayoutPicture> found, string? name, string? description)
    {
        switch (member.Space, member.Local)
        {
            case (DocxSpaces.Pic, "pic"):
                return Picture(member, relationships, found, name, description);

            case (DocxSpaces.Wps, "wsp"):
                return Shape(member, DocxSpaces.Wps, name, description, relationships, found);

            case (DocxSpaces.Wpg, "wgp"):
                return Group(member, relationships, found, name, description, DocxSpaces.Wpg, "grpSpPr");

            case (DocxSpaces.Wpc, "wpc"):
                return Group(member, relationships, found, name, description, DocxSpaces.Wpc, "bg");

            case (DocxSpaces.C, "chart"):
                return member.Attribute(DocxSpaces.R, "id") is { } chart && relationships[chart] is { External: false } chartPart
                    ? new DrawingChart(null, name, description, chartPart.Target)
                    : null;

            case (DocxSpaces.Dgm, "relIds"):
                string? Part(string id) => member.Attribute(DocxSpaces.R, id) is { } rel && relationships[rel] is { External: false } related ? related.Target : null;
                return new DrawingDiagram(null, name, description, Part("dm"), Part("lo"), Part("qs"), Part("cs"));

            default:
                return null;
        }
    }

    private DrawingPicture Picture(DocxElement picture, DocxRelationships relationships, Dictionary<string, LayoutPicture> found, string? name, string? description)
    {
        var properties = picture.Child(DocxSpaces.Pic, "spPr");
        var fill = picture.Child(DocxSpaces.Pic, "blipFill") is { } blip ? DrawingPictureFill.Of(blip) : new DrawingPictureFill(null, null, default, false, default, 1);
        Find(fill.Embed ?? fill.Link, relationships, found);

        var nonVisual = picture.Child(DocxSpaces.Pic, "nvPicPr")?.Child(DocxSpaces.Pic, "cNvPr");
        return new DrawingPicture(
            DrawingTransform.Of(properties?.Child(DocxSpaces.A, "xfrm")),
            nonVisual?.Attribute("name") ?? name, nonVisual?.Attribute("descr") ?? description,
            fill, DrawingShapeGeometry.Of(properties), DrawingLine.Of(properties?.Child(DocxSpaces.A, "ln")),
            DrawingEffects.Of(properties?.Child(DocxSpaces.A, "effectLst")));
    }

    private DrawingShape Shape(DocxElement shape, string space, string? name, string? description, DocxRelationships relationships,
                               Dictionary<string, LayoutPicture> found)
    {
        var properties = shape.Child(space, "spPr");
        var fill = DrawingFill.In(properties);
        if (fill is DrawingPictureFill picture) Find(picture.Embed ?? picture.Link, relationships, found);

        var nonVisual = shape.Child(space, "cNvPr");
        return new DrawingShape(
            DrawingTransform.Of(properties?.Child(DocxSpaces.A, "xfrm")),
            nonVisual?.Attribute("name") ?? name, nonVisual?.Attribute("descr") ?? description,
            DrawingShapeGeometry.Of(properties), fill, DrawingLine.Of(properties?.Child(DocxSpaces.A, "ln")),
            DrawingEffects.Of(properties?.Child(DocxSpaces.A, "effectLst")),
            DrawingStyleRefs.Of(shape.Child(space, "style")),
            DrawingTextBody.Of(shape.Child(space, "bodyPr")),
            shape.Child(space, "txbx")?.Child(DocxSpaces.W, "txbxContent"),
            shape.Child(space, "txBody"));
    }

    private DrawingGroup Group(DocxElement group, DocxRelationships relationships, Dictionary<string, LayoutPicture> found, string? name, string? description,
                               string space, string properties)
    {
        var members = new List<DrawingObject>();
        foreach (var member in group.Elements())
        {
            DrawingObject? read = (member.Space, member.Local) switch
            {
                (DocxSpaces.Wps, "wsp") => Shape(member, DocxSpaces.Wps, null, null, relationships, found),
                (DocxSpaces.Pic, "pic") => Picture(member, relationships, found, null, null),
                (DocxSpaces.Wpg, "grpSp") => Group(member, relationships, found, null, null, DocxSpaces.Wpg, "grpSpPr"),
                (DocxSpaces.Wpg, "graphicFrame") or (DocxSpaces.Wpc, "graphicFrame") => Framed(member, relationships, found),
                (DocxSpaces.Wpc, "wpc") => Group(member, relationships, found, null, null, DocxSpaces.Wpc, "bg"),
                _ => null,
            };

            if (read is not null) members.Add(read);
        }

        var own = group.Child(space, properties);
        return new DrawingGroup(DrawingTransform.Of(own?.Child(DocxSpaces.A, "xfrm")), name, description, members, DrawingFill.In(own));
    }

    /// <summary>A chart or diagram set in a group, framed: what it draws, placed where its frame says.</summary>
    private DrawingObject? Framed(DocxElement frame, DocxRelationships relationships, Dictionary<string, LayoutPicture> found)
    {
        var data = frame.Child(DocxSpaces.A, "graphic")?.Child(DocxSpaces.A, "graphicData");
        var transform = DrawingTransform.Of(frame.Child(frame.Space, "xfrm"));
        foreach (var member in data?.Elements() ?? [])
            if (Graphic(member, relationships, found, null, null) is { } read)
                return read with { Transform = transform };

        return null;
    }

    /// <summary>The picture the relationship <paramref name="id"/> leads to, found where the document keeps it and remembered by the id.</summary>
    private void Find(string? id, DocxRelationships relationships, Dictionary<string, LayoutPicture> found)
    {
        if (pictures is null || id is null || found.ContainsKey(id) || relationships[id] is not { } relationship) return;

        var named = relationship.External ? relationship.Target : relationship.Target.TrimStart('/');
        if (pictures(named) is { } picture) found[id] = picture;
        else _unfound++;
    }
}
