using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// Pages of a PDF's text read as sheets of pieces (<see cref="PdfImposition"/>), and sheets written back as pages.
/// <para>
/// <strong>A sheet is written as PDF says it, so the file is the text.</strong> A sheet that is one drawing's part shown as a page
/// shows it — upright or by quarter turns — is that page through a crop box (<c>/CropBox</c>, <c>/Rotate</c>): the part of a page
/// split, nothing redrawn. Any other sheet is a page placing each piece as a form (8.10) — <c>q a b c d e f cm x y w h re W n /P0 Do
/// Q</c> — and a page written so is read back as those pieces, so a sheet split, merged or set on paper again is worked out from the
/// drawings it places, never from a form of a form. A page's drawing becomes a form by its one content stream being made one, so
/// nothing is copied; a page of several streams has them joined into a form of their own.
/// </para>
/// </summary>
internal static class PdfImpositions
{
    /// <summary>US Letter, as readers take a page that does not say its size (7.7.3.3).</summary>
    private static readonly LayoutRect Letter = new(0, 0, 612, 792);

    /// <summary>The operators that place one piece, in the order they are written.</summary>
    private static readonly string[] Placing = ["q", "cm", "re", "W", "n", "Do", "Q"];

    /// <summary>Page <paramref name="index"/>, object <paramref name="page"/>, as a sheet of pieces, each lying where it lies on it.</summary>
    public static PdfImposition Read(PdfLookup lookup, int index, long page)
    {
        var body = lookup.Objects.Object(page)?.Part(Roles.Body);
        var reach = new PdfReach(new Dictionary<long, ContentNode>(), lookup.Objects);
        var box = PdfPageBox.Of(body, reach);
        var whole = new LayoutRect(box.Size);
        var fromUser = PdfImposition.Rounded(box.FromUser);

        var placed = Placed(lookup, reach, body, fromUser);
        var pieces = placed is not null
            ? placed.Select(piece => piece with { Origins = [new PdfImposedOrigin(index, PdfImposition.Rounded(LayoutRect.Intersect(piece.Bounds, whole)), LayoutMatrix.Identity)] })
            : [new PdfImposedPiece(Drawing(lookup, page, body), Crop(reach, body), fromUser, [new PdfImposedOrigin(index, whole, LayoutMatrix.Identity)])];

        return PdfImposition.Of(box.Size, pieces);
    }

    /// <summary>How page <paramref name="page"/> is shown: from its user space to it as shown.</summary>
    public static LayoutMatrix FromUser(PdfLookup lookup, long page) =>
        PdfImposition.Rounded(PdfPageBox.Of(lookup.Objects.Object(page)?.Part(Roles.Body), new PdfReach(new Dictionary<long, ContentNode>(), lookup.Objects)).FromUser);

    /// <summary>The drawing a page that places no forms of ours draws: its contents, its resources, its media box.</summary>
    private static PdfImposedDrawing Drawing(PdfLookup lookup, long page, ContentNode? body)
    {
        var reach = new PdfReach(new Dictionary<long, ContentNode>(), lookup.Objects);
        return new PdfImposedDrawing(
            PdfValues.Entry(body, "Contents")?.Print() ?? "[]",
            PdfValues.Entry(body, "Resources")?.Print() ?? "<< >>",
            reach.Rectangle(PdfValues.Entry(body, "MediaBox")) ?? Letter)
        {
            Page = page,
            Group = PdfValues.Entry(body, "Group")?.Print(),
        };
    }

    /// <summary>What of page <paramref name="page"/> is shown, in its user space: its crop box within its media box.</summary>
    public static LayoutRect Crop(PdfLookup lookup, long page) =>
        Crop(new PdfReach(new Dictionary<long, ContentNode>(), lookup.Objects), lookup.Objects.Object(page)?.Part(Roles.Body));

    /// <summary>A page's crop box: what of its media box it says is shown, or the whole of it.</summary>
    private static LayoutRect Crop(PdfReach reach, ContentNode? body)
    {
        var media = reach.Rectangle(PdfValues.Entry(body, "MediaBox")) ?? Letter;
        return reach.Rectangle(PdfValues.Entry(body, "CropBox")) is { } cropped && LayoutRect.Intersect(cropped, media) is { IsEmpty: false, Width: > 0, Height: > 0 } inside
            ? PdfImposition.Rounded(inside)
            : PdfImposition.Rounded(media);
    }

    /// <summary>
    /// The pieces a page places, where everything it draws is forms placed as a sheet places them — null for a page that draws anything
    /// else, which is a drawing of its own.
    /// </summary>
    private static List<PdfImposedPiece>? Placed(PdfLookup lookup, PdfReach reach, ContentNode? body, LayoutMatrix fromUser)
    {
        var operations = new List<(string Operator, List<ContentNode> Operands)>();
        foreach (var stream in lookup.Items(PdfValues.Entry(body, "Contents")))
        {
            if (reach.Operations(stream) is not { } content) return null;

            foreach (var part in content.Children)
            {
                if (part.Kind != PdfKinds.Operation) continue;
                if (part.Trouble is not null) return null;

                string? name = null;
                var operands = new List<ContentNode>();
                foreach (var piece in part.Children)
                {
                    if (piece.Kind == PdfKinds.Operator) name = piece.Text;
                    else if (piece.Role != Roles.Trivia && piece.Kind != Kinds.Comment) operands.Add(piece);
                }

                if (name is null) return null;
                operations.Add((name, operands));
            }
        }

        if (operations.Count == 0 || operations.Count % Placing.Length != 0) return null;

        var forms = lookup.Entry(lookup.Entry(body, "Resources"), "XObject");
        var pieces = new List<PdfImposedPiece>();
        for (var at = 0; at < operations.Count; at += Placing.Length)
        {
            for (var step = 0; step < Placing.Length; step++)
                if (operations[at + step].Operator != Placing[step]) return null;

            if (Numbers(operations[at + 1].Operands, 6) is not { } m || Numbers(operations[at + 2].Operands, 4) is not { } r) return null;
            if (PdfValues.Name(operations[at + 5].Operands.SingleOrDefault()) is not { } named) return null;
            if (PdfValues.Reference(PdfValues.Entry(forms, named)) is not { } form || Form(lookup, reach, form) is not { } drawing) return null;

            var place = new LayoutMatrix(m[0], m[1], m[2], m[3], m[4], m[5]);
            var clip = LayoutRect.Intersect(new LayoutRect(new LayoutPoint(r[0], r[1]), new LayoutPoint(r[0] + r[2], r[1] + r[3])), drawing.Media);
            if (clip.IsEmpty) continue;

            pieces.Add(new PdfImposedPiece(drawing, PdfImposition.Rounded(clip), PdfImposition.Rounded(place * fromUser), []));
        }

        return pieces;

        static double[]? Numbers(List<ContentNode> operands, int count)
        {
            if (operands.Count != count) return null;

            var numbers = new double[count];
            for (var at = 0; at < count; at++)
            {
                if (PdfValues.Number(operands[at]) is not { } number) return null;
                numbers[at] = number;
            }

            return numbers;
        }
    }

    /// <summary>The drawing form <paramref name="number"/> is, where it is one placed as it draws — no matrix of its own; null otherwise.</summary>
    private static PdfImposedDrawing? Form(PdfLookup lookup, PdfReach reach, long number)
    {
        var said = lookup.Objects.Object(number)?.Part(Roles.Body);
        if (PdfValues.Name(lookup.Resolved(PdfValues.Entry(said, "Subtype"))) != "Form") return null;
        if (PdfValues.Entry(said, "Matrix") is { } matrix && !reach.Matrix(matrix, LayoutMatrix.Identity).IsIdentity) return null;
        if (reach.Rectangle(PdfValues.Entry(said, "BBox")) is not { } box) return null;

        return new PdfImposedDrawing(PdfWritten.Reference(number), PdfValues.Entry(said, "Resources")?.Print() ?? "<< >>", PdfImposition.Rounded(box))
        {
            Form = number,
            Group = PdfValues.Entry(said, "Group")?.Print(),
        };
    }

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// From the user space of a page written of <paramref name="sheet"/> to the page as shown: the crop box turned, for a sheet shown as
    /// a page shows a drawing; the sheet, its media box from the origin, for any other.
    /// </summary>
    public static LayoutMatrix FromUser(PdfImposition sheet) =>
        sheet.Plain() is { } plain ? PdfImposition.Shown(plain.Piece.Clip, plain.Rotate / 90) : new LayoutMatrix(1, 0, 0, -1, 0, sheet.Size.Height);

    /// <summary>
    /// The page <paramref name="page"/> shows its sheet as: its entries and any object written in its own stretch after it, and the forms
    /// it places — and, gathered into <paramref name="edit"/>, the forms made and the streams it shares with other pages.
    /// </summary>
    public static void Write(PdfTextEdit edit, PdfLookup lookup, PdfNewPage page)
    {
        var sheet = page.Sheet ?? throw new ArgumentException("Only a page shown as a sheet is written as one.", nameof(page));
        if (sheet.Plain() is { } plain)
        {
            foreach (var (key, value) in PlainEntries(edit, lookup, plain.Piece, plain.Rotate)) page.Entries[key] = value;
            return;
        }

        var names = new Dictionary<PdfImposedDrawing, string>();
        var placements = new StringBuilder();
        var toUser = new LayoutMatrix(1, 0, 0, -1, 0, sheet.Size.Height);

        foreach (var piece in sheet.Pieces)
        {
            if (!names.TryGetValue(piece.Drawing, out var name))
            {
                name = "P" + names.Count.ToString(CultureInfo.InvariantCulture);
                names[piece.Drawing] = name;
                page.Forms[piece.Drawing] = Form(edit, lookup, piece.Drawing);
            }

            var m = PdfImposition.Rounded(piece.ToSheet * toUser);
            placements.Append("q ").Append(string.Join(' ', new[] { m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY }.Select(PdfWritten.Number))).Append(" cm ")
                .Append(string.Join(' ', new[] { piece.Clip.X, piece.Clip.Y, piece.Clip.Width, piece.Clip.Height }.Select(PdfWritten.Number))).Append(" re W n ")
                .Append(PdfWritten.Name(name)).Append(" Do Q\n");
        }

        var content = edit.Number();
        page.Entries["Type"] = "/Page";
        page.Entries["MediaBox"] = Rectangle(new LayoutRect(sheet.Size));
        page.Entries["Resources"] = PdfWritten.Dictionary([("XObject", PdfWritten.Dictionary(names.Select(pair => (pair.Value, PdfWritten.Reference(page.Forms[pair.Key])))))]);
        page.Entries["Contents"] = PdfWritten.Reference(content);

        var stream = placements.ToString().TrimEnd('\n');
        page.Objects = PdfWritten.Object(content, PdfWritten.Dictionary([("Length", stream.Length.ToString(CultureInfo.InvariantCulture))]), stream);
    }
    /// <summary>A rectangle as PDF writes one: <c>[left bottom right top]</c>.</summary>
    public static string Rectangle(LayoutRect rect) =>
        PdfWritten.Array(new[] { rect.Left, rect.Top, rect.Right, rect.Bottom }.Select(PdfWritten.Number));

    /// <summary>
    /// The entries of a page that is <paramref name="piece"/>'s drawing through a crop box turned <paramref name="rotate"/> degrees: a
    /// page's own entries where it was a page's — its contents shared with whatever else draws them — or a page drawing the form.
    /// </summary>
    private static Dictionary<string, string> PlainEntries(PdfTextEdit edit, PdfLookup lookup, PdfImposedPiece piece, int rotate)
    {
        var drawing = piece.Drawing;
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);

        if (drawing.Page is { } page && drawing.Form is null)
        {
            foreach (var (key, value) in PdfValues.Entries(lookup.Objects.Object(page)?.Part(Roles.Body)))
                if (!Own.Contains(key)) entries.TryAdd(key, value.Print());

            foreach (var stream in lookup.Items(PdfValues.Entry(lookup.Objects.Object(page)?.Part(Roles.Body), "Contents")))
                if (PdfValues.Reference(stream) is { } number) edit.Share(number);
        }
        else
        {
            entries["Type"] = "/Page";
            entries["MediaBox"] = Rectangle(drawing.Media);
            entries["Resources"] = drawing.Resources;
            entries["Contents"] = drawing.Contents;
            if (drawing.Group is { } group) entries["Group"] = group;
            if (drawing.Form is { } form) edit.Share(form);
        }

        // A page shows its whole media box upright unless it says otherwise (7.7.3.3), so a part that is the whole drawing, upright, is
        // that drawing's page again, saying nothing of either.
        if (PdfImposition.Rounded(piece.Clip) != PdfImposition.Rounded(drawing.Media)) entries["CropBox"] = Rectangle(piece.Clip);
        if (rotate != 0) entries["Rotate"] = rotate.ToString(CultureInfo.InvariantCulture);
        return entries;
    }

    /// <summary>What a page says of itself alone, which a page written of its drawing says again of its own: everything else it shares.</summary>
    private static readonly HashSet<string> Own = new(StringComparer.Ordinal) { "Parent", "CropBox", "Rotate", "Annots", "StructParents", "B", "Thumb", "PieceInfo", "ID", "PZ", "SeparationInfo", "AA" };

    /// <summary>
    /// The form <paramref name="drawing"/> is placed as: itself, where it is one; a page's one content stream made a form; or a form of a
    /// page's several streams, joined.
    /// </summary>
    private static long Form(PdfTextEdit edit, PdfLookup lookup, PdfImposedDrawing drawing)
    {
        if (drawing.Form is { } form)
        {
            edit.Share(form);
            return form;
        }

        var streams = lookup.Items(lookup.Objects.Object(drawing.Page ?? 0)?.Part(Roles.Body) is { } page ? PdfValues.Entry(page, "Contents") : null);
        if (streams.Count == 1 && PdfValues.Reference(streams[0]) is { } single)
        {
            edit.Set(single, "Type", "/XObject");
            edit.Set(single, "Subtype", "/Form");
            edit.Set(single, "BBox", Rectangle(drawing.Media));
            edit.Set(single, "Resources", drawing.Resources);
            if (drawing.Group is { } group) edit.Set(single, "Group", group);
            edit.Share(single);
            return single;
        }

        var reach = new PdfReach(new Dictionary<long, ContentNode>(), lookup.Objects);
        var joined = string.Join("\n", streams.Select(stream => reach.Operations(stream)?.Print().TrimEnd('\r', '\n') ?? string.Empty));
        var entries = new List<(string Key, string Value)>
        {
            ("Type", "/XObject"), ("Subtype", "/Form"), ("BBox", Rectangle(drawing.Media)), ("Resources", drawing.Resources),
            ("Length", joined.Length.ToString(CultureInfo.InvariantCulture)),
        };
        if (drawing.Group is { } joinedGroup) entries.Add(("Group", joinedGroup));

        return edit.Add(PdfWritten.Dictionary(entries), joined);
    }
}
