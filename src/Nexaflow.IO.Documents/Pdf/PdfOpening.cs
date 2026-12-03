using Nexaflow.IO.Documents.Pdf.Resources;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Logging;

namespace Nexaflow.IO.Documents.Pdf;

/// <summary>Opening a PDF as the PDFs people have are opened: forgiving of the damage most of them carry.</summary>
public static class PdfOpening
{
    /// <summary>
    /// The document <paramref name="stream"/> holds, or null where it cannot be read — malformed beyond recovery, or locked
    /// with a password. The document owns the stream from here on, closed with it; a cancelled <paramref name="ct"/> closes it
    /// mid-read, and throws.
    /// </summary>
    public static PdfDocument? TryOpen(Stream stream, CancellationToken ct)
    {
        var cancelHook = default(CancellationTokenRegistration);
        try
        {
            ct.ThrowIfCancellationRequested();

            // Registered before the parse starts, so a token cancelled while it reads still bites.
            var reading = stream;
            cancelHook = ct.Register(() => { try { reading.Dispose(); } catch (ObjectDisposedException) { } });

            var document = PdfDocument.Open(stream, Options());
            cancelHook.Dispose();
            return document;
        }
        catch (Exception failure) when (failure is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            cancelHook.Dispose();
            stream.Dispose();
            return null;
        }
        catch
        {
            cancelHook.Dispose();
            stream.Dispose();
            ct.ThrowIfCancellationRequested();
            throw;
        }
    }

    /// <summary>How a document is read.</summary>
    public static ParsingOptions Options() => new()
    {
        // Plenty of files in the wild have a broken cross-reference table or a font the writer never embedded: strict parsing
        // turns them away, lenient parsing finds the objects by scanning for them and carries on.
        UseLenientParsing = true,
        SkipMissingFonts = true,

        // A document locked with an owner's password and no reader's — marked not to be copied, which any reader still
        // opens — opens with none; one that needs a secret does not.
        Password = string.Empty,

        FilterProvider = PdfFilterProvider.Instance,

        // Colours an ICC profile describes go through Windows' colour engine, as every colour-managed reader draws them.
        IccProfileService = IccColourEngine.Shared,
        Logger = QuietPdfLog.Instance,
    };

    /// <summary>PdfPig's account of the damage it read past, which nobody reads.</summary>
    private sealed class QuietPdfLog : ILog
    {
        public static QuietPdfLog Instance { get; } = new();

        public void Debug(string message) { }

        public void Debug(string message, Exception ex) { }

        public void Warn(string message) { }

        public void Error(string message) { }

        public void Error(string message, Exception ex) { }
    }
}
