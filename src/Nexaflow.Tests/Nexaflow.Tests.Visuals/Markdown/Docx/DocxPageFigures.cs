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
            var unpacked = Path.Combine(Path.GetTempPath(), "docx-figures", Guid.NewGuid().ToString("N")[..8]);
            try
            {
                var text = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, path, unpacked).GetAwaiter().GetResult();

                UiThread.Run(() =>
                {
                    // The pictures it names are read from where it was unpacked, as a Writing page reads them.
                    // What the process holds before the document is read, so what reading, laying and typing in it holds is what it adds.
                    var floor = GC.GetTotalMemory(forceFullCollection: true);
                    var floorPrivate = Process.GetCurrentProcess().PrivateMemorySize64;

                    var pictures = SurfacePictures.Finding(new DocumentPictures(VirtualFileSystem.Instance, unpacked));
                    var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, new ContentInputs(Pictures: pictures));
                    var watch = Stopwatch.StartNew();
                    var state = EditState.For(text);
                    var laid = engine.Lay("docx", state, AvaloniaStyles.Light, 1000, true);
                    var first = watch.ElapsedMilliseconds;

                    // A word typed a third of the way in, a letter at a time as a reader types it — each an edit of the document as it
                    // then stands: the first keystroke, and the middle of the later ones once the code it runs is warm.
                    var middle = text.IndexOf("<w:t>", text.Length / 3, StringComparison.Ordinal);
                    var keystrokes = new List<long>();
                    var held = GC.GetTotalMemory(forceFullCollection: true) - floor;
                    var laidPrivate = Process.GetCurrentProcess().PrivateMemorySize64 - floorPrivate;
                    var (paused, full) = (GC.GetTotalPauseDuration(), GC.CollectionCount(2));
                    for (var letter = 0; letter < Typed && middle > 0; letter++)
                    {
                        state = state.MoveCaretTo(middle + 5 + letter).Write("x");
                        watch.Restart();
                        engine.Lay("docx", state, AvaloniaStyles.Light, 1000, true);
                        keystrokes.Add(watch.ElapsedMilliseconds);
                    }

                    (paused, full) = (GC.GetTotalPauseDuration() - paused, GC.CollectionCount(2) - full);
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
                                      + $" typing {Typed} letters paused {paused.TotalMilliseconds:F0} ms collecting, {full} full collection(s)");
                });
            }
            finally
            {
                try { Directory.Delete(unpacked, recursive: true); } catch (IOException) { }
            }
        }
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
}
