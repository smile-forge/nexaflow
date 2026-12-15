using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Media;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Engine.Languages;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// Pictures of a Word document's pages as the docx language lays them, through the real engine and painter — for comparing with what Word
/// draws while the language is worked on. Opt-in: <c>NEXAFLOW_DOCX_PAGES</c> names the documents (several apart by <c>;</c>), and
/// <c>NEXAFLOW_WRITE_FIGURES</c> the folder the pictures are written to, a picture of each page.
/// </summary>
[TestClass]
[TestCategory("UI")]
[NoCoverage("writes pictures of a document's pages")]
public class DocxPageFigures
{
    /// <summary>How many letters are typed to time a keystroke, the middle of the later half taken as the time once warm.</summary>
    private const int Typed = 12;

    [TestMethod]
    public void WritePagesOfEachDocument()
    {
        var documents = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_PAGES");
        var folder = Environment.GetEnvironmentVariable("NEXAFLOW_WRITE_FIGURES");
        if (string.IsNullOrEmpty(documents) || string.IsNullOrEmpty(folder)) Assert.Inconclusive("set NEXAFLOW_DOCX_PAGES and NEXAFLOW_WRITE_FIGURES to write the pictures");

        Directory.CreateDirectory(folder);

        foreach (var path in documents.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var unpacked = TestTemp.CreateSubdirectory("docx-figures-").FullName;
            try
            {
                var opened = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, path, unpacked).GetAwaiter().GetResult();
                var text = opened.Document.ToString();

                UiThread.Run(() =>
                {
                    // The pictures it names are read from inside the package, as a Writing page reads them.
                    // What the process holds before the document is read, so what reading, laying and typing in it holds is what it adds.
                    var floor = GC.GetTotalMemory(forceFullCollection: true);
                    var floorPrivate = Process.GetCurrentProcess().PrivateMemorySize64;

                    var pictures = SurfacePictures.Finding(new DocumentPictures(VirtualFileSystem.Instance, opened.Folder));
                    var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, new ContentInputs(Pictures: pictures));
                    var watch = Stopwatch.StartNew();
                    var state = WrittenState.AtEnd(text);
                    var laid = engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, true, state.State);
                    var first = watch.ElapsedMilliseconds;

                    // A word typed a third of the way in, a letter at a time as a reader types it — each an edit of the document as it
                    // then stands: the first keystroke, and the middle of the later ones once the code it runs is warm.
                    var middle = text.IndexOf("<w:t>", text.Length / 3, StringComparison.Ordinal);
                    var keystrokes = new List<long>();
                    var held = GC.GetTotalMemory(forceFullCollection: true) - floor;
                    var laidPrivate = Process.GetCurrentProcess().PrivateMemorySize64 - floorPrivate;
                    var (paused, full) = (GC.GetTotalPauseDuration(), GC.CollectionCount(2));
                    var allocated = GC.GetAllocatedBytesForCurrentThread();
                    for (var letter = 0; letter < Typed && middle > 0; letter++)
                    {
                        state = state.MoveCaretTo(middle + 5 + letter).OnceWritten(w => w.Writing("x"));
                        watch.Restart();
                        engine.Lay("docx", state.Document, AvaloniaStyles.Light, 1000, true, state.State);
                        keystrokes.Add(watch.ElapsedMilliseconds);
                    }

                    (paused, full) = (GC.GetTotalPauseDuration() - paused, GC.CollectionCount(2) - full);
                    allocated = (GC.GetAllocatedBytesForCurrentThread() - allocated) / Math.Max(1, keystrokes.Count);
                    var again = keystrokes.Count > 0 ? keystrokes[0] : 0;
                    var warm = keystrokes.Count > 1 ? keystrokes.Skip(Typed / 2).Order().ElementAt((keystrokes.Count - (Typed / 2)) / 2) : again;

                    var name = Path.GetFileNameWithoutExtension(path);
                    var page = 0;
                    foreach (var sheet in laid.Root.Children)
                    {
                        var box = sheet.Bounds;
                        using var picture = AvaloniaPainter.Painted(laid.Root, box, 1, Brushes.Black, Brushes.White);
                        picture?.Save(Path.Combine(folder, $"{name}-{++page:000}.png"));
                    }

                    var heldPainted = GC.GetTotalMemory(forceFullCollection: true) - floor;
                    var addedPrivate = Process.GetCurrentProcess().PrivateMemorySize64 - floorPrivate;
                    GC.KeepAlive(engine);

                    Console.WriteLine($"{name}: {page} page(s), laid in {first} ms, laid again after a keystroke in {again} ms ({warm} ms warm), {laid.Trouble.Count} trouble");
                    Console.WriteLine($"{name}: held {Mb(held)} MB laid ({Mb(laidPrivate)} MB more private memory), {Mb(heldPainted)} MB typed in and every page painted ({Mb(addedPrivate)} MB more private memory);"
                                      + $" typing {Typed} letters paused {paused.TotalMilliseconds:F0} ms collecting, {full} full collection(s), {Mb(allocated)} MB made a letter");
                });
            }
            finally
            {
                try { Directory.Delete(unpacked, recursive: true); } catch (IOException) { }
            }
        }
    }

    /// <summary>
    /// Where a document's memory goes, a layer at a time, each held while the next is measured: the text it is held as, what the parser reads
    /// it to, what the stages work that over to — without keeping their work, and keeping it — and all of it read, worked over and laid as a
    /// page lays it. Opt-in, as the pictures are: <c>NEXAFLOW_DOCX_PAGES</c> names the documents.
    /// </summary>
    [TestMethod]
    public void WhereEachDocumentsMemoryGoes()
    {
        var documents = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_PAGES");
        if (string.IsNullOrEmpty(documents)) Assert.Inconclusive("set NEXAFLOW_DOCX_PAGES to the documents to measure");

        foreach (var path in documents.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var unpacked = TestTemp.CreateSubdirectory("docx-figures-").FullName;
            try
            {
                var text = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, path, unpacked).GetAwaiter().GetResult().Document.ToString();

                UiThread.Run(() =>
                {
                    var floor = GC.GetTotalMemory(forceFullCollection: true);
                    var read = DocxParser.Parse(text);
                    var parsed = GC.GetTotalMemory(forceFullCollection: true) - floor;

                    var bare = Worked(read, memory: null);
                    var worked = GC.GetTotalMemory(forceFullCollection: true) - floor - parsed;
                    GC.KeepAlive(bare);
                    bare = null;

                    var kept = Worked(read, new StageMemory());
                    var keeping = GC.GetTotalMemory(forceFullCollection: true) - floor - parsed;
                    var nodes = read.SelfAndDescendants().ToList();
                    var elements = kept.SelfAndDescendants().OfType<DocxElement>().ToList();
                    var attributes = elements.Sum(element => element.Attributes.Count);
                    var said = elements.Sum(element => element.Attributes.Sum(attribute => (long)attribute.Value.Length));
                    Console.WriteLine($"{Path.GetFileNameWithoutExtension(path)}: read as {nodes.Count:N0} pieces, {nodes.Count(node => node.IsLeaf):N0} of them leaves"
                                      + $" holding {Mb(nodes.Where(node => node.IsLeaf).Sum(node => (long)node.Width * 2))} MB of characters;"
                                      + $" worked over, {elements.Count:N0} elements with {attributes:N0} attributes saying {Mb(said * 2)} MB");
                    nodes = null;
                    elements = null;

                    GC.KeepAlive(kept);
                    GC.KeepAlive(read);
                    (read, kept) = (null!, null!);

                    var before = GC.GetTotalMemory(forceFullCollection: true);
                    var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
                    var laid = engine.Lay("docx", ContentDocument.Of(text), AvaloniaStyles.Light, 1000, false);
                    var all = GC.GetTotalMemory(forceFullCollection: true) - before;
                    GC.KeepAlive(laid);
                    GC.KeepAlive(engine);

                    Console.WriteLine($"{Path.GetFileNameWithoutExtension(path)}: text {Mb((long)text.Length * 2)} MB, read {Mb(parsed)} MB,"
                                      + $" worked over {Mb(worked)} MB more ({Mb(keeping)} MB keeping the stages' work), all of it laid {Mb(all)} MB"
                                      + $" — so the laying {Mb(all - parsed - keeping)} MB");
                });
            }
            finally
            {
                try { Directory.Delete(unpacked, recursive: true); } catch (IOException) { }
            }
        }

        static ContentNode Worked(ContentNode tree, StageMemory? memory)
        {
            var showing = new ContentShowing("docx", AvaloniaStyles.Light, false, null, 0, ContentInputs.None) { Reads = ContentLanguages.Reads, Memory = memory };
            foreach (var stage in Shipped.Docx.Stages(tree, showing).OfType<IAstStage>()) tree = stage.Run(tree);
            return tree;
        }
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
}
