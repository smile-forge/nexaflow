using System.Text;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.IO.Documents.Pdf.Resources;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.TextParity;

/// <summary>
/// One thing the editor shows, as both sides are handed it: content that flows — a document in its language, laid in a column — or
/// one sheet of content whose reading is pages, laid as paper lays it.
/// </summary>
/// <param name="Set">The family of samples it comes from — its folder under <c>test-samples</c>.</param>
/// <param name="Name">What the report calls it.</param>
/// <param name="Language">The language it is written in — null for markdown, the engine's default.</param>
/// <param name="Source">What the engine reads.</param>
/// <param name="Sheet">For a page of paged content, which sheet is shown, counted from nought; null for content that flows.</param>
/// <param name="Inputs">What the content reads beside its source — a PDF's fonts, pictures and colours.</param>
internal sealed record Sample(string Set, string Name, string? Language, string Source, int? Sheet = null, Func<ContentInputs>? Inputs = null)
{
    /// <summary>The width content that flows is laid in: a comfortable reading column, the bench's own.</summary>
    public const double Room = 900;

    /// <summary>The sheet a page is laid on: A4 at a device-independent pixel to a 96th of an inch.</summary>
    public static readonly LayoutSize Paper = new(794, 1123);

    /// <summary>Laid as a print of its own on <see cref="Paper"/>, in whatever medium a side lays in.</summary>
    public ContentPrint Printed(LayoutStyle style) =>
        new(Name, Nexaflow.Markdown.Editing.ContentDocument.Of(Source), style, Inputs?.Invoke(), Language);
}

/// <summary>Every sample the comparison is run over, read from the shared corpus and the repository's largest document.</summary>
internal static class Corpus
{
    /// <summary>How many pages of a PDF are compared: enough to meet what a document draws, few enough to keep a run short.</summary>
    private const int PagesPerPdf = 3;

    public static IReadOnlyList<Sample> All(string? only)
    {
        var samples = new List<Sample>();

        foreach (var path in Sorted("markdown")) samples.Add(new Sample("markdown", Path.GetFileName(path), null, File.ReadAllText(path)));
        samples.Add(new Sample("markdown", "MarkdownSupport.md", null,
                               File.ReadAllText(Path.Combine(TestSampleData.RepoRoot, "docs", "MarkdownSupport.md"))));

        foreach (var path in Sorted("rtf")) samples.Add(new Sample("rtf", Path.GetFileName(path), RtfParser.Language, File.ReadAllText(path, Encoding.Latin1)));
        foreach (var path in Sorted("code")) samples.Add(new Sample("code", Path.GetFileName(path), Path.GetExtension(path).TrimStart('.'), File.ReadAllText(path)));
        foreach (var path in Sorted("text")) samples.Add(new Sample("text", Path.GetFileName(path), "text", Read(path)));
        foreach (var path in Sorted("json")) samples.Add(new Sample("json", Path.GetFileName(path), "json", File.ReadAllText(path)));

        foreach (var path in Sorted("pdf")) samples.AddRange(Pages(path));

        if (only is null) return samples;

        var parts = only.Split(",", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. samples.Where(sample => parts.Any(part => sample.Name.Contains(part, StringComparison.OrdinalIgnoreCase)))];
    }

    private static IEnumerable<string> Sorted(string set) => TestSampleData.Files(set).OrderBy(path => path, StringComparer.OrdinalIgnoreCase);

    /// <summary>A text file as the editor reads one: whatever its byte order mark says, UTF-8 where it says nothing.</summary>
    private static string Read(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>The first pages of a PDF, opened as the PDF feature opens one — none, where it does not open.</summary>
    private static IEnumerable<Sample> Pages(string path)
    {
        PdfTextDocument? read = null;
        UglyToad.PdfPig.PdfDocument? document = null;

        try
        {
            document = PdfOpening.TryOpen(File.OpenRead(path), default);
            if (document is null) yield break;

            read = PdfAsText.Read(document, default);
        }
        catch (Exception)
        {
            yield break;
        }

        var text = read.Text;
        var opened = document;
        var resources = new Lazy<ContentInputs>(() =>
        {
            var held = PdfDocumentResources.Of(opened);
            held.Reading(PdfObjects.Of(Nexaflow.Markdown.Editing.ContentDocument.Of(text)));
            return new ContentInputs(PdfResources: held);
        });

        for (var page = 0; page < Math.Min(PagesPerPdf, Math.Max(1, document.NumberOfPages)); page++)
            yield return new Sample("pdf", $"{Path.GetFileName(path)}#p{page + 1}", PdfParser.Language, text, page, () => resources.Value);
    }
}
