using System.IO;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// A copy of a sample PDF opened as its tab opens it, and its pages read as the reader draws them: what each says, in reading order, a
/// space between each word; what its dictionary writes; and the page as the document's text writes it.
/// </summary>
internal static class PdfSessions
{
    /// <summary>A copy of the sample <paramref name="sample"/> in a folder of its own, so a test may edit and save it.</summary>
    public static string Copy(string sample)
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory().FullName, sample);
        File.Copy(TestSampleData.Path("pdf", sample), path);
        return path;
    }

    /// <summary>The document at <paramref name="path"/>, open as its tab opens it.</summary>
    public static async Task<PdfDocumentSession> OpenedAsync(string path)
    {
        var session = new PdfDocumentSession(path, VirtualFileSystem.Instance);
        Assert.IsTrue(await session.OpenAsync(CancellationToken.None), $"{Path.GetFileName(path)} opens");
        return session;
    }

    /// <summary>What each page of <paramref name="session"/> now says, as the engine draws it.</summary>
    public static List<string> Said(PdfDocumentSession session) =>
        [.. Enumerable.Range(0, session.Pages.Count).Select(index => Said(session, index))];

    /// <summary>What page <paramref name="index"/> of what <paramref name="session"/> now shows says, as the engine draws it.</summary>
    public static string Said(PdfDocumentSession session, int index) =>
        string.Join(" ", DrawnAsync(session, index, CancellationToken.None).GetAwaiter().GetResult().Lines
            .Select(static line => string.Concat(line.Select(static piece => piece.Says)))
            .SelectMany(static line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));

    /// <summary>
    /// Page <paramref name="index"/> of what <paramref name="session"/> now shows, as the engine works it over on the document's paper —
    /// whatever it draws arrived first.
    /// </summary>
    public static async Task<PdfDrawnPage> DrawnAsync(PdfDocumentSession session, int index, CancellationToken ct) =>
        DrawnOn((await session.Paper.WorkedOverAsync(session.PrintableOf(session.Pages.Document), index, ct)).Root);

    /// <summary>The page a reading the engine worked over holds: the part itself where it is one.</summary>
    public static PdfDrawnPage DrawnOn(ContentPart page) =>
        page.Node as PdfDrawnPage ?? page.Children.Select(static part => part.Node).OfType<PdfDrawnPage>().Single();

    /// <summary>What page <paramref name="index"/>'s dictionary writes under <paramref name="key"/>, as the text writes it; null where it writes nothing.</summary>
    public static string? Entry(PdfPageFacts pages, int index, string key) =>
        PdfValues.Entry(pages.Objects.Object(pages.PageObject(index)!.Value)?.Part(Roles.Body), key)?.Print();

    /// <summary>Page <paramref name="index"/> as the document's text writes it: its own objects, what it draws and what it holds.</summary>
    public static string Written(PdfPageFacts pages, int index)
    {
        var (start, end) = pages.Objects.PageStretch(index);
        return pages.Document.Slice(start, end - start);
    }

    /// <summary>Asserts <paramref name="size"/> is <paramref name="width"/> by <paramref name="height"/> points, to a hundredth.</summary>
    public static void AssertSize(double width, double height, LayoutSize size, string? message = null)
    {
        Assert.AreEqual(width, size.Width, 0.01, message);
        Assert.AreEqual(height, size.Height, 0.01, message);
    }
}
