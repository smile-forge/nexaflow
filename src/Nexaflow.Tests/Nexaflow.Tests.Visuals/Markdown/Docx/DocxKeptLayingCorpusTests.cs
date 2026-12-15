using System;
using System.Collections.Generic;
using System.IO;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// Real Word documents typed in, laid as each would be laid from nothing: letters typed and taken back at stretches through each body — a paragraph, a
/// table's cell — each keystroke laid from what was laid before, its change followed through the stages, the rows and blocks it reached laid again, and the
/// pages poured again from where it landed. Opt-in: <c>NEXAFLOW_DOCX_TYPED</c> names the documents, several apart by <c>;</c>.
/// </summary>
[TestClass]
[CoversNode("docx-editing")]
public class DocxKeptLayingCorpusTests
{
    /// <summary>How far through each document's text a word is typed.</summary>
    private static readonly double[] Through = [0.1, 0.3, 0.5, 0.7, 0.9];

    [TestMethod]
    public void EveryDocument_TypedInAndTakenBack_IsLaidAsFromNothing()
    {
        var documents = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_TYPED");
        if (string.IsNullOrEmpty(documents)) Assert.Inconclusive("set NEXAFLOW_DOCX_TYPED to the documents to type in");

        foreach (var path in documents.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var unpacked = TestTemp.CreateSubdirectory("docx-typed-").FullName;
            try
            {
                var text = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, path, unpacked).GetAwaiter().GetResult().Document.ToString();
                UiThread.Run(() => Typed(Path.GetFileNameWithoutExtension(path), text));
            }
            finally
            {
                try { Directory.Delete(unpacked, recursive: true); } catch (IOException) { }
            }
        }
    }

    /// <summary><paramref name="text"/>, a document, typed in at each stretch through it and in a table's cell where it has one — then the letters taken back.</summary>
    private static void Typed(string name, string text)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(text);
        engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        var places = new List<(string What, int At)>();
        foreach (var through in Through)
            if (Words(state.Document.ToString(), (int)(text.Length * through)) is { } at) places.Add(($"{through:P0} through", at));

        var cell = text.IndexOf("<w:tc>", StringComparison.Ordinal);
        if (cell >= 0 && Words(text, cell) is { } inCell) places.Add(("a table's cell", inCell));

        foreach (var (what, at) in places)
        {
            for (var letter = 0; letter < 3; letter++) state = state.MoveCaretTo(at + letter).OnceWritten(w => w.Writing("x"));
            Same(engine, state, $"{name}: three letters typed {what}");

            state = state.Select(at, at + 3).OnceWritten(w => w.Writing(string.Empty));
            Same(engine, state, $"{name}: the letters taken back {what}");
        }
    }

    /// <summary>Where the words of the first run of text at or after <paramref name="from"/> start, or null where there is none.</summary>
    private static int? Words(string text, int from)
    {
        var at = text.IndexOf("<w:t", from, StringComparison.Ordinal);
        while (at >= 0 && at + 4 < text.Length && text[at + 4] is not ('>' or ' ')) at = text.IndexOf("<w:t", at + 4, StringComparison.Ordinal);
        if (at < 0) return null;

        var close = text.IndexOf('>', at);
        return close < 0 || text[close - 1] == '/' ? null : close + 1;
    }

    /// <summary>The document as typed, laid as it was laid from what was laid before, against it laid from nothing.</summary>
    private static void Same(ContentEngine engine, WrittenState state, string what) =>
        DocxKeptLayingTests.Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false),
                                 engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, false, state.State), what);
}
