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
/// drew it (<see cref="CorpusFidelity"/>): a document unpacked as the Writing page unpacks it, its pictures read from where it was unpacked.
/// <para>
/// Opt-in, local and long: <c>NEXAFLOW_DOCX_CORPUS</c> names the corpus — <c>documents\docx\</c> beside Word's renders in
/// <c>renders\word\docx\</c>. <c>NEXAFLOW_DOCX_CORPUS_ONLY</c> names the documents to take, by id, comma-separated;
/// <c>NEXAFLOW_DOCX_CORPUS_LIMIT</c> takes only that many. What it writes goes in <c>docx-fidelity\</c> beside the corpus. It fails only when
/// reading or laying a document throws.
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
            Assert.Inconclusive("Set NEXAFLOW_DOCX_CORPUS to a corpus holding documents\\docx and renders\\word\\docx to run this sweep.");
            return;
        }

        var only = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_ONLY")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _ = int.TryParse(Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_CORPUS_LIMIT"), out var limit);

        var sweep = new CorpusFidelity("docx", ("word", "Word"), "docx", Read);
        var escaped = sweep.Sweep(corpus, only, limit);

        if (escaped.Count > 0)
            Assert.Fail($"{escaped.Count} document(s) threw while we read or laid them. {Path.Combine(corpus, "docx-fidelity", "summary.txt")}\n"
                        + string.Join('\n', escaped.Take(10)));
    }

    /// <summary><paramref name="file"/> unpacked into <paramref name="folder"/>, its pictures read from there, and the folder let go of once it is laid.</summary>
    private static CorpusReading Read(string file, string folder)
    {
        var text = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, file, folder).GetAwaiter().GetResult();
        return new CorpusReading(text, new DocumentPictures(VirtualFileSystem.Instance, folder), () =>
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A picture still being read keeps its folder a moment longer; the next sweep's unpacking writes over it.
            }
        });
    }
}
