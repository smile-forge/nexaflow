using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Nexaflow.IO.Documents.Pdf.Resources;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf;

/// <summary>
/// The bytes of the streams a PDF's text holds without them (<see cref="PdfAsText.HeldKey"/>), still packed as their dictionaries
/// say: <c>/Held true</c> is the stream of that object's number in the document the text was read from; <c>/Held n</c> is the stream
/// added as <c>n</c> since — a picture put in place of another — which the document never had. One for each document, however
/// often it is asked for (<see cref="Of"/>), so whatever edits its text and whatever writes it out hold the same streams.
/// </summary>
public sealed class PdfHeldStreams
{
    private static readonly ConditionalWeakTable<PdfDocument, PdfHeldStreams> Held = new();

    private readonly PdfDocument _document;
    private readonly ConcurrentDictionary<int, byte[]> _added = new();
    private int _last;

    private PdfHeldStreams(PdfDocument document) => _document = document;

    /// <summary>The streams held for <paramref name="document"/>'s text.</summary>
    public static PdfHeldStreams Of(PdfDocument document) => Held.GetValue(document, static read => new PdfHeldStreams(read));

    /// <summary>
    /// The stream of object <paramref name="number"/>, generation <paramref name="generation"/>, as the document packs it — or null
    /// where the document has no stream of that number.
    /// </summary>
    public byte[]? Original(long number, int generation)
    {
        var resources = PdfDocumentResources.Of(_document);
        lock (resources.Reading)
        {
            try
            {
                return resources.Scanner.Get(new IndirectReference(number, generation))?.Data is StreamToken stream ? stream.Data.ToArray() : null;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                return null;
            }
        }
    }

    /// <summary>Holds <paramref name="packed"/> — a stream's bytes, packed as the dictionary that will name it says — and returns the number it is held as.</summary>
    public int Add(byte[] packed)
    {
        var key = Interlocked.Increment(ref _last);
        _added[key] = packed;
        return key;
    }

    /// <summary>The stream added as <paramref name="key"/>, or null where none was.</summary>
    public byte[]? Added(int key) => _added.TryGetValue(key, out var packed) ? packed : null;
}
