using System;
using System.IO;
using System.Threading;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Documents.Pdf;
using UglyToad.PdfPig;

namespace Nexaflow.Features.Pdf.Reading;

/// <summary>
/// One opened PDF, read whole — its text, outline, properties, images and scans — plus the two things that have to be torn down with
/// it: the stream it was read from and the cancellation hook that kills that stream.
/// <para>
/// PdfPig is entirely synchronous, so a <see cref="CancellationToken"/> can't interrupt it directly — the parse would run to completion
/// long after the caller stopped caring. Disposing the underlying stream is the lever that does work: the next read inside PdfPig
/// throws and the whole parse unwinds. That matters because the search sweep reads candidates one after another, so one wedged file
/// delays every file behind it, and the tab that started the sweep may already be closed.
/// </para>
/// </summary>
internal sealed class PdfDocumentScope : IDisposable
{
    private readonly Stream _stream;
    private readonly CancellationTokenRegistration _cancelHook;

    public PdfDocument Document { get; }

    private PdfDocumentScope(PdfDocument document, Stream stream, CancellationTokenRegistration cancelHook)
    {
        Document    = document;
        _stream     = stream;
        _cancelHook = cancelHook;
    }

    /// <summary>
    /// Opens <paramref name="path"/> for reading, or returns null when it isn't a PDF this can make sense of — corrupt, encrypted with a
    /// password we don't have, locked, or gone. Null means "couldn't tell", which callers must keep distinct from "read it, there was no
    /// text".
    /// <para>
    /// Read through <paramref name="vfs"/> rather than <see cref="File"/> so a PDF inside an archive or on a location works too: for a
    /// real path this is just a <c>FileStream</c>, and for a virtual one the entry is materialised first. A PDF is read at random — its
    /// cross-reference table first, from the end.
    /// </para>
    /// </summary>
    public static async Task<PdfDocumentScope?> TryOpenAsync(IVirtualFileSystem vfs, string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        Stream stream;
        try { stream = await vfs.OpenReadAsync(path, ReadIntent.Random, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch { return null; }   // locked, denied or gone: "not readable", as a parse that fails is

        return TryOpen(stream, ct);
    }

    /// <summary>
    /// Reads <paramref name="stream"/> as a PDF, or returns null as <see cref="TryOpenAsync"/> does. The scope owns the stream from
    /// here: it is disposed with the scope, or at once when the parse fails.
    /// </summary>
    public static PdfDocumentScope? TryOpen(Stream stream, CancellationToken ct)
    {
        var cancelHook = default(CancellationTokenRegistration);
        try
        {
            ct.ThrowIfCancellationRequested();

            // Registered before the parse starts, so a token cancelled during Open() still bites.
            var toKill = stream;
            cancelHook = ct.Register(() => { try { toKill.Dispose(); } catch { } });

            // Read as every reader of a PDF here reads one (PdfOpening), but for the text it extracts: the text a page shows, not
            // what its crop box or a clip leaves out — the other half of a sheet split in two, the rest of a page merged onto a sheet
            // beside others. Its paths are only extracted, never drawn, so clipping them is pure cost.
            var options = PdfOpening.Options();
            options.ClipPaths = false;
            options.ClipLetters = true;
            var document = PdfDocument.Open(stream, options);

            return new PdfDocumentScope(document, stream, cancelHook);
        }
        catch (OperationCanceledException)
        {
            cancelHook.Dispose();
            stream.Dispose();
            throw;
        }
        catch
        {
            // Every other failure — encrypted, malformed beyond recovery, locked, denied — is "not readable", not a crash. The caller
            // falls back to scanning the raw bytes.
            cancelHook.Dispose();
            stream.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        // The hook first: it holds a reference to the stream and must not fire mid-teardown.
        _cancelHook.Dispose();
        try { Document.Dispose(); } catch { }
        try { _stream.Dispose(); } catch { }
    }
}
