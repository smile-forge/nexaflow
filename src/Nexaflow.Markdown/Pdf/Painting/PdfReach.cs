using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// The objects a page reaches: its own, written in its stretch, and every other the reading holds (<see cref="PdfObjects"/>) — so a
/// reference is followed to what it names wherever it is written, and a value is read as what it means.
/// </summary>
internal sealed class PdfReach(IReadOnlyDictionary<long, ContentNode> own, PdfObjects? objects)
{
    /// <summary>How many references are followed one after another before a value is taken to lead nowhere — a loop.</summary>
    private const int Hops = 16;

    /// <summary>The object numbered <paramref name="number"/>, or null.</summary>
    public ContentNode? Object(long number) => own.TryGetValue(number, out var found) ? found : objects?.Object(number);

    /// <summary>The object <paramref name="value"/> refers to, or null where it refers to none.</summary>
    public ContentNode? ObjectOf(ContentNode? value) => PdfValues.Reference(value) is { } number ? Object(number) : null;

    /// <summary><paramref name="value"/>, with every reference on the way followed to the value it names.</summary>
    public ContentNode? Resolved(ContentNode? value)
    {
        for (var hop = 0; hop < Hops && value is { Kind: PdfKinds.Reference }; hop++)
            value = ObjectOf(value) is { } found ? found.Part(Roles.Body) : null;

        return value is { Kind: PdfKinds.Reference } ? null : value;
    }

    /// <summary>The value a dictionary — itself reached through references — gives <paramref name="key"/>, reached through any too.</summary>
    public ContentNode? Entry(ContentNode? dictionary, string key) => Resolved(PdfValues.Entry(Resolved(dictionary), key));

    /// <summary>The number a dictionary gives <paramref name="key"/>, or <paramref name="otherwise"/>.</summary>
    public double Number(ContentNode? dictionary, string key, double otherwise) => PdfValues.Number(Entry(dictionary, key)) ?? otherwise;

    /// <summary>The name a dictionary gives <paramref name="key"/>, or null.</summary>
    public string? Name(ContentNode? dictionary, string key) => PdfValues.Name(Entry(dictionary, key));

    /// <summary>The operations of the stream the object <paramref name="value"/> names — or is — holds, or null where it holds none.</summary>
    public ContentNode? Operations(ContentNode? value)
    {
        var found = value is { Kind: PdfKinds.Object } ? value : ObjectOf(value);
        return found?.Children.FirstOrDefault(static part => part.Kind == PdfKinds.Stream)?.Part(Roles.Body);
    }

    /// <summary>The dictionary of the stream object <paramref name="value"/> names — or is.</summary>
    public ContentNode? StreamDictionary(ContentNode? value)
    {
        var found = value is { Kind: PdfKinds.Object } ? value : ObjectOf(value);
        return found?.Part(Roles.Body);
    }

    /// <summary>The object number <paramref name="value"/> refers to, or null.</summary>
    public static long? Number(ContentNode? value) => PdfValues.Reference(value);

    /// <summary>A 3 by 2 matrix written as six numbers, or <paramref name="otherwise"/>.</summary>
    public Nexaflow.Markdown.Layout.LayoutMatrix Matrix(ContentNode? value, Nexaflow.Markdown.Layout.LayoutMatrix otherwise) =>
        PdfValues.Numbers(Resolved(value)) is [var a, var b, var c, var d, var e, var f, ..] ? new(a, b, c, d, e, f) : otherwise;

    /// <summary>A rectangle written as two corners, in either order, or null.</summary>
    public Nexaflow.Markdown.Layout.LayoutRect? Rectangle(ContentNode? value) =>
        PdfValues.Numbers(Resolved(value)) is [var x0, var y0, var x1, var y1, ..]
            ? new Nexaflow.Markdown.Layout.LayoutRect(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0))
            : null;
}
