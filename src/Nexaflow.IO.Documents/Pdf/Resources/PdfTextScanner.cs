using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pdf;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokenization;
using UglyToad.PdfPig.Tokenization.Scanner;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// A PDF's objects served to PdfPig from its text (<see cref="PdfObjects"/>) rather than from a file, so what is read is the document
/// as it now stands, whatever was done to its text: each object read where the text writes it, its value as written; a stream the
/// text writes as its operators handed over as those operators, unpacked; one it holds without its data (<see cref="PdfAsText.HeldKey"/>)
/// handed over with the bytes held for it (<see cref="PdfHeldStreams"/>), packed as its dictionary says.
/// <para>
/// <strong>By number only.</strong> There is no file to read through, so nothing is read in order: a move through it finds nothing.
/// </para>
/// <para>
/// <strong>What it served stays what it served.</strong> Whatever reads an object through it keeps what it made of it, so the scanner
/// is told which text to read (<see cref="Reads"/>) and says whether an object it served reads otherwise there — when whatever read
/// through it is to be made again over a scanner of its own.
/// </para>
/// <para>Used one question at a time, as PdfPig's own scanner is.</para>
/// </summary>
internal sealed class PdfTextScanner(PdfHeldStreams held, StackDepthGuard guard) : IPdfTokenScanner
{
    private static readonly NameToken HeldKey = NameToken.Create(PdfAsText.HeldKey);
    private static readonly NameToken LengthKey = NameToken.Create("Length");

    /// <summary>What a stream written as its operators no longer says once it is handed over unpacked.</summary>
    private static readonly string[] Unpacked = ["Filter", "DecodeParms", "DL"];

    private readonly Dictionary<long, (string Written, ObjectToken Token)> _served = [];
    private readonly Dictionary<IndirectReference, IToken> _replaced = [];
    private PdfObjects? _objects;

    /// <summary>
    /// Reads <paramref name="objects"/> from now on — and whether an object already served reads otherwise there, so what was made of
    /// it no longer holds.
    /// </summary>
    public bool Reads(PdfObjects objects)
    {
        if (ReferenceEquals(objects, _objects)) return false;
        _objects = objects;

        foreach (var (number, (written, _)) in _served)
            if (objects.Object(number)?.Print() != written)
                return true;

        return false;
    }

    public ObjectToken? Get(IndirectReference reference)
    {
        if (_replaced.TryGetValue(reference, out var replaced)) return new ObjectToken(XrefLocation.File(0), reference, replaced);
        if (_served.TryGetValue(reference.ObjectNumber, out var known)) return known.Token;
        if (_objects?.Object(reference.ObjectNumber) is not { } written) return null;

        var generation = PdfValues.Number(written.Part(PdfRoles.Generation)) is { } said and >= 0 ? (int)said : 0;
        var token = new ObjectToken(XrefLocation.File(0), new IndirectReference(reference.ObjectNumber, generation), Value(written, reference.ObjectNumber, generation));

        _served[reference.ObjectNumber] = (written.Print(), token);
        return token;
    }

    /// <summary>The value object <paramref name="written"/> holds: as the text writes it, and with its stream where it has one.</summary>
    private IToken Value(ContentNode written, long number, int generation)
    {
        var said = written.Part(Roles.Body) is { } body ? PdfKeyTokens.Read(body.Print()) : null;
        if (said is not DictionaryToken dictionary) return said ?? NullToken.Instance;

        var operations = written.Children.FirstOrDefault(static part => part.Kind == PdfKinds.Stream)?.Part(Roles.Body);
        var holding = dictionary.Data.ContainsKey(HeldKey.Data);
        if (operations is null && !holding) return dictionary;

        var entries = dictionary.Data.ToDictionary(static pair => NameToken.Create(pair.Key), static pair => pair.Value);
        byte[] data;
        if (holding)
        {
            data = held.Bytes(PdfValues.Entry(written.Part(Roles.Body), PdfAsText.HeldKey), number, generation) ?? [];
            entries.Remove(HeldKey);
        }
        else
        {
            data = PdfFromText.Operators(operations!);
            foreach (var key in Unpacked) entries.Remove(NameToken.Create(key));
        }

        entries[LengthKey] = new NumericToken(data.Length);
        return new StreamToken(new DictionaryToken(entries), data);
    }

    public void ReplaceToken(IndirectReference reference, IToken token) => _replaced[reference] = token;

    // ── Nothing read in order ────────────────────────────────────────────────

    public StackDepthGuard StackDepthGuard { get; } = guard;

    public long CurrentPosition => 0;

    public long Length => 0;

    public IToken CurrentToken => NullToken.Instance;

    public bool MoveNext() => false;

    public void Seek(long position)
    {
    }

    public bool TryReadToken<T>(out T token) where T : class, IToken
    {
        token = null!;
        return false;
    }

    public void RegisterCustomTokenizer(byte firstByte, ITokenizer tokenizer)
    {
    }

    public void DeregisterCustomTokenizer(ITokenizer tokenizer)
    {
    }

    public void Dispose()
    {
    }
}
