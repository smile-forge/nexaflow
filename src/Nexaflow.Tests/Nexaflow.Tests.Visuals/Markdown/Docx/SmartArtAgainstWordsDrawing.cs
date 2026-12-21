using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Diagrams;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Languages;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Markdown.Layout.Docx.Diagrams;
using Nexaflow.Markdown.Layout.Docx.Drawing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// Each diagram — SmartArt — of the documents <c>NEXAFLOW_SMARTART_WORD</c> names (paths, semicolon-separated) laid as we lay it, beside the
/// drawing Word saved of it in the package (<c>word/diagrams/drawingN.xml</c>): every shape we draw, by the layout node it is, its preset and its
/// box, and every shape Word drew, with its words — written to the test's output, and to the file <c>NEXAFLOW_SMARTART_WORD_REPORT</c> names
/// where it names one. Word's saved drawing is the
/// oracle a layout is held to; it is read here and nowhere else. Laid with every text taken to fit, so what is compared is what the layout
/// places — or, where <c>NEXAFLOW_SMARTART_WORD_FIT=1</c>, with its text fitted as painting fits it; <c>NEXAFLOW_SMARTART_WORD_ALL=1</c> lists
/// every shape, drawn or not, with every value its constraints set.
/// </summary>
[TestClass]
[NoCoverage("opt-in comparison of SmartArt layouts with the drawing Word saved of each, over documents named by an environment variable")]
public class SmartArtAgainstWordsDrawing
{
    private sealed class AllFit : ISmartArtTextFit
    {
        public bool Fits(SmartArtLaid laid) => true;
        public double Needed(SmartArtLaid laid) => 0;
    }

    [TestMethod]
    public void EveryDiagram_ShapeByShape_BesideWordsSavedDrawing()
    {
        var list = Environment.GetEnvironmentVariable("NEXAFLOW_SMARTART_WORD");
        if (string.IsNullOrEmpty(list)) Assert.Inconclusive("Set NEXAFLOW_SMARTART_WORD to the documents to compare, semicolon-separated.");

        var said = new StringBuilder();
        foreach (var path in list.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            said.AppendLine($"#### {Path.GetFileNameWithoutExtension(path)}");
            var folder = Nexaflow.Tests.Fixtures.TestTemp.CreateSubdirectory("smartart-word-").FullName;
            var text = DocxPackage.UnpackAsync(VirtualFileSystem.Instance, path, folder).GetAwaiter().GetResult().Document.ToString();
            var tree = Shipped.Docx.Parser()(text).Tree;
            var showing = new ContentShowing("docx", AvaloniaStyles.Light, false, null, 0, ContentInputs.None) { Reads = ContentLanguages.Reads };
            foreach (var stage in Shipped.Docx.Stages(tree, showing).OfType<IAstStage>()) tree = stage.Run(tree);

            using var zip = ZipFile.OpenRead(path);
            foreach (var drawing in tree.SelfAndDescendants().OfType<DocxDrawing>())
            {
                if (drawing.Children.OfType<DocxDiagramUse>().FirstOrDefault() is not { Diagram: { Presentation: { } presentation, Data: { } data } diagram }) continue;

                var extent = Regex.Match(drawing.Print(), "extent cx=\"(\\d+)\" cy=\"(\\d+)\"");
                var (width, height) = (double.Parse(extent.Groups[1].Value) / 12700, double.Parse(extent.Groups[2].Value) / 12700);
                said.AppendLine($"== {diagram.DataPart}  extent {width:0.#} x {height:0.#} pt");

                // Its text fitted as painting fits it, where NEXAFLOW_SMARTART_WORD_FIT asks; every text taken to fit otherwise.
                SmartArtLaid laid = null!;
                if (Environment.GetEnvironmentVariable("NEXAFLOW_SMARTART_WORD_FIT") == "1" && tree is DocxDocument document)
                    UiThread.Run(() =>
                    {
                        var medium = AvaloniaMedium.OnThisThread;
                        var types = new DocxTypesetting(medium, document.Facts);
                        var canvas = new DrawingCanvas(medium, document.Facts.Theme, new Dictionary<string, LayoutPicture>(), (_, _) => null, types.StandIns);
                        var painting = new SmartArtPainting(diagram, canvas, types,
                                                            DocxParts.Named(ContentPart.Of(tree), diagram.DataPart));
                        laid = new SmartArtLayingOut(presentation, data, painting).Lay(width, height);
                    });
                else
                    laid = new SmartArtLayingOut(presentation, data, new AllFit()).Lay(width, height);
                said.AppendLine("  ours:");
                // Every shape, drawn or not, with every value its constraints set, where NEXAFLOW_SMARTART_WORD_ALL asks; those drawn otherwise.
                var all = Environment.GetEnvironmentVariable("NEXAFLOW_SMARTART_WORD_ALL") == "1";
                foreach (var shape in laid.SelfAndDescendants().Where(shape => all || shape.Draws || shape.Shows).OrderBy(shape => all ? 0 : shape.Y).ThenBy(shape => all ? 0 : shape.X))
                    said.AppendLine($"    {shape.Node.Name,-22} {shape.Preset ?? "-",-18} {shape.X,7:0.#},{shape.Y,7:0.#}  {shape.Width,7:0.#} x {shape.Height,7:0.#}  rot {shape.Rotation:0}{(shape.Draws ? "" : "  (text only)")}{(shape.Connector is null ? "" : "  conn")}"
                                    + (all ? "  " + string.Join(' ', shape.Values.Select(value => $"{value.Key}={value.Value:0.#}")) : ""));

                var name = diagram.DataPart?.Replace("data", "drawing", StringComparison.Ordinal).TrimStart('/');
                var entry = zip.Entries.FirstOrDefault(each => string.Equals(each.FullName, name, StringComparison.OrdinalIgnoreCase));
                said.AppendLine($"  word ({name}{(entry is null ? ": none" : "")}):");
                if (entry is null) continue;

                using var reader = new StreamReader(entry.Open());
                var xml = reader.ReadToEnd();
                foreach (Match shape in Regex.Matches(xml, "<dsp:sp .*?</dsp:sp>", RegexOptions.Singleline))
                {
                    var value = shape.Value;
                    var off = Regex.Match(value, "<a:off x=\"(-?\\d+)\" y=\"(-?\\d+)\"");
                    var ext = Regex.Match(value, "<a:ext cx=\"(\\d+)\" cy=\"(\\d+)\"");
                    var rot = Regex.Match(value, "<a:xfrm[^>]*rot=\"(-?\\d+)\"");
                    var words = string.Join(" ", Regex.Matches(value, "<a:t>([^<]*)</a:t>").Select(match => match.Groups[1].Value));
                    double Pt(Group group) => double.Parse(group.Value, CultureInfo.InvariantCulture) / 12700;
                    said.AppendLine($"    {Regex.Match(value, "prst=\"([^\"]+)\"").Groups[1].Value,-18} {Pt(off.Groups[1]),7:0.#},{Pt(off.Groups[2]),7:0.#}  {Pt(ext.Groups[1]),7:0.#} x {Pt(ext.Groups[2]),7:0.#}  rot {(rot.Success ? double.Parse(rot.Groups[1].Value) / 60000 : 0):0}  '{words}'");
                }
            }
        }

        Console.WriteLine(said.ToString());
        if (Environment.GetEnvironmentVariable("NEXAFLOW_SMARTART_WORD_REPORT") is { Length: > 0 } report) File.WriteAllText(report, said.ToString());
    }
}

