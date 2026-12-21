using System;
using System.IO;
using System.Linq;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Writing.Docx;

/// <summary>
/// Every Word document of a corpus read, laid into its pages as the Writing page lays it, and its first page held against the same page as Word
/// drew it (<see cref="CorpusFidelity"/>): a document unpacked as the Writing page unpacks it, its pictures read from its package — all at hand, as
/// the page has them once they have arrived (<see cref="PackagePictures"/>).
/// <para>
/// Opt-in, local and long: <c>NEXAFLOW_DOCX_CORPUS</c> names the corpus — <c>documents\docx\</c> beside Word's renders in
/// <c>renders\word\docx\</c>. <c>NEXAFLOW_DOCX_CORPUS_ONLY</c> names the documents to take, by id, comma-separated;
/// <c>NEXAFLOW_DOCX_CORPUS_LIMIT</c> takes only that many; <c>NEXAFLOW_DOCX_CORPUS_WORKERS</c> lays that many at once (1 times each document
/// alone), else all the cores but two. What it writes goes in <c>docx-fidelity\</c> beside the corpus. It fails where a document or a measure
/// falls below the bar.
/// </para>
/// </summary>
[TestClass]
[NoCoverage("opt-in fidelity sweep over an external corpus of Word documents")]
public class DocxCorpusFidelityTests
{
    [TestMethod]
    public void EveryDocument_IsLaidAndItsFirstPageHeldAgainstWord()
    {
        if (Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS") is not { Length: > 0 } corpus)
        {
            Assert.Inconclusive("Set NEXAFLOW_DOCX_CORPUS to a corpus holding documents\\docx and Word's pages of them, renders\\word\\docx and renders\\word\\results.jsonl, to run this sweep.");
            return;
        }

        var only = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_ONLY")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _ = int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_LIMIT"), out var limit);
        _ = int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_WORKERS"), out var workers);

        var here = Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Tests", "Nexaflow.Tests.Features.Viewers", "Writing", "Docx");
        var bar = CorpusBar.Read(Path.Combine(here, "docx-word-bar.txt"), Path.Combine(here, "docx-word-ledger.txt"));

        // Word's pages are its screen's, so ours are as the Writing page shows them: in the body, its headers and footers drawn faint.
        var sweep = new CorpusFidelity("docx", ("word", "Word"), "docx", Read, shown: true);
        var failures = sweep.Sweep(corpus, bar, only, limit, workers);

        if (failures.Count > 0)
            Assert.Fail($"{failures.Count} thing(s) fall below the bar. {Path.Combine(corpus, "docx-fidelity", "summary.txt")}\n" + string.Join('\n', failures.Take(25)));
    }

    /// <summary>
    /// <paramref name="file"/> unpacked into <paramref name="folder"/>, its pictures read from there, and the folder let go of once it is laid — tagged
    /// with what it holds that the bar can name: SmartArt by its layout, charts, VML and its text, text boxes, embedded objects and imported chunks.
    /// </summary>
    private static CorpusReading Read(string file, string folder)
    {
        var opened = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, file, folder).GetAwaiter().GetResult();
        var text = opened.Document.ToString();
        return new CorpusReading(text, PackagePictures.Of(File.ReadAllBytes(file)), () =>
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A picture still being read keeps its folder a moment longer; the next sweep's unpacking writes over it.
            }
        })
        {
            Tagging = () => Tagged(text),
        };
    }

    /// <summary>The features <paramref name="text"/>, a package unpacked as text, holds, by the names the bar and its ledger use.</summary>
    private static string[] Tagged(string text)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);
        foreach (System.Text.RegularExpressions.Match layout in Layouts.Matches(text)) tags.Add("smartart:" + layout.Groups[1].Value);

        foreach (var (said, tag) in Features)
            if (text.Contains(said, StringComparison.Ordinal)) tags.Add(tag);

        return [.. tags];
    }

    /// <summary>A SmartArt layout definition's name, the last step of its unique id.</summary>
    private static readonly System.Text.RegularExpressions.Regex Layouts = new("layoutDef\\b[^>]*\\buniqueId=\"(?:[^\"]*/)?([^\"/]+)\"", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>What the markup says where a document holds each feature the bar names.</summary>
    private static readonly (string Said, string Tag)[] Features =
    [
        ("chartSpace", "chart"), ("<v:textbox", "vml-text"), ("<w:pict", "vml"), ("txbxContent", "text-box"), ("<o:OLEObject", "embedded-object"),
        ("<w:altChunk", "imported-chunk"),
    ];
}
