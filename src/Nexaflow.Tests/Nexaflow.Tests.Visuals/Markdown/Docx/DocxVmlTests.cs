using System;
using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx.Drawing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A drawing written in VML (<c>w:pict</c>) is drawn as Word draws it: placed where its style says, its geometry worked out from the path
/// and formulas it or the shape type it names writes — a shape type Word writes once serving every shape after that names it — its text
/// box's words set in it, its group's members placed in the group's own space, and WordArt's text bent to its guides.
/// </summary>
[TestClass]
[CoversNode("docx-drawings")]
public class DocxVmlTests
{
    private const string Spaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:v=\"urn:schemas-microsoft-com:vml\" "
        + "xmlns:o=\"urn:schemas-microsoft-com:office:office\" "
        + "xmlns:w10=\"urn:schemas-microsoft-com:office:word\"";

    /// <summary>Word's text box shape type, as it writes it the first time a document uses one.</summary>
    private const string TextBoxType =
        "<v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\">"
        + "<v:stroke joinstyle=\"miter\"/><v:path gradientshapeok=\"t\" o:connecttype=\"rect\"/></v:shapetype>";

    private static string Words(string body)
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true) + $"<w:document {Spaces}><w:body>{body}</w:body></w:document>";
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);

        Assert.AreEqual(0, laid.Trouble.Count, string.Join("; ", laid.Trouble.Select(trouble => trouble.Message)));
        return string.Join(' ', laid.Tree.Root.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text));
    }

    private static string Box(string id, string style, string word) =>
        $"<v:shape id=\"{id}\" type=\"#_x0000_t202\" style=\"{style}\"><v:textbox><w:txbxContent><w:p><w:r><w:t>{word}</w:t></w:r></w:p></w:txbxContent></v:textbox></v:shape>";

    [TestMethod]
    public void TextBoxes_FloatingAndOnTheLine_DrawTheirWords_TheShapeTypeWrittenOnceServingBoth() => UiThread.Run(() =>
    {
        var words = Words(
            "<w:p><w:r><w:pict>" + TextBoxType
            + Box("Text Box 1", "position:absolute;margin-left:36pt;margin-top:12pt;width:144pt;height:36pt;z-index:1;mso-position-horizontal-relative:margin", "Floating")
            + "<w10:wrap type=\"square\"/></w:pict></w:r></w:p>"
            + "<w:p><w:r><w:t>Between</w:t></w:r></w:p>"
            + "<w:p><w:r><w:pict>" + Box("Text Box 2", "width:144pt;height:36pt", "Inline") + "</w:pict></w:r></w:p>");

        foreach (var word in (string[])["Floating", "Between", "Inline"]) StringAssert.Contains(words, word);
    });

    [TestMethod]
    public void AGroup_PlacesItsMembersInItsOwnSpace_AndDrawsTheirText() => UiThread.Run(() =>
    {
        var words = Words(
            "<w:p><w:r><w:pict><v:group style=\"position:absolute;margin-left:0;margin-top:0;width:200pt;height:100pt;z-index:1\" coordsize=\"2000,1000\">"
            + "<v:rect style=\"position:absolute;left:0;top:0;width:1000;height:1000\" fillcolor=\"#4f81bd\"><v:textbox><w:txbxContent><w:p><w:r><w:t>Left</w:t></w:r></w:p></w:txbxContent></v:textbox></v:rect>"
            + "<v:oval style=\"position:absolute;left:1000;top:0;width:1000;height:1000\"><v:textbox><w:txbxContent><w:p><w:r><w:t>Right</w:t></w:r></w:p></w:txbxContent></v:textbox></v:oval>"
            + "</v:group></w:pict></w:r></w:p>");

        StringAssert.Contains(words, "Left");
        StringAssert.Contains(words, "Right");
    });

    [TestMethod]
    public void AVmlGeometry_IsWorkedOutFromItsPathFormulasAndAdjustValues() => UiThread.Run(() =>
    {
        var medium = AvaloniaMedium.OnThisThread;

        // Word's picture frame: a rectangle its formulas set out from its box by half its line and half a pixel more.
        string[] frame = ["if lineDrawn pixelLineWidth 0", "sum @0 1 0", "sum 0 0 @1", "prod @2 1 2", "prod @3 21600 pixelWidth", "prod @3 21600 pixelHeight",
                          "sum @0 0 1", "prod @6 1 2", "prod @7 21600 pixelWidth", "sum @8 21600 0", "prod @7 21600 pixelHeight", "sum @10 21600 0"];
        var picture = new VmlGeometry(0, 0, 21600, 21600, "m@4@5l@4@11@9@11@9@5xe", frame, [], true, true).Outlines(200, 100, 0, medium);
        AssertBounds(new LayoutRect(-0.5, -0.5, 200, 100), picture.Single().Shape.Bounds, "the frame where no line is drawn");
        var lined = new VmlGeometry(0, 0, 21600, 21600, "m@4@5l@4@11@9@11@9@5xe", frame, [], true, true).Outlines(200, 100, 3, medium);
        AssertBounds(new LayoutRect(-2, -2, 203, 103), lined.Single().Shape.Bounds, "the frame with a line three pixels wide");

        // An ellipse by angle — a whole turn — and one by its quadrants, each filling its box.
        var turned = new VmlGeometry(0, 0, 21600, 21600, "al10800,10800,10800,10800,0,23592960xe", [], [], true, true).Outlines(120, 60, 0, medium);
        AssertBounds(new LayoutRect(0, 0, 120, 60), turned.Single().Shape.Bounds, "an ellipse drawn by angle");

        var quadrants = new VmlGeometry(0, 0, 21600, 21600, "m10800,qx21600,10800,10800,21600,,10800,10800,xe", [], [], true, true).Outlines(120, 60, 0, medium);
        AssertBounds(new LayoutRect(0, 0, 120, 60), quadrants.Single().Shape.Bounds, "an ellipse drawn by quadrants");

        // An adjust value moves what its formula places: a band from it to the foot, its own coordinate origin taken off.
        var band = new VmlGeometry(100, 0, 1000, 1000, "m100,@0l1100,@0,1100,1000,100,1000xe", ["val #0"], [250], true, true).Outlines(100, 100, 0, medium);
        AssertBounds(new LayoutRect(0, 25, 100, 75), band.Single().Shape.Bounds, "a band from the adjust value down");

        // A subpath ended by e is an outline of its own, unfilled where it says nf.
        var two = new VmlGeometry(0, 0, 10, 10, "m,l10,10enfm10,l,10e", [], [], true, true).Outlines(10, 10, 0, medium);
        Assert.AreEqual(2, two.Count);
        Assert.AreEqual(("norm", "none"), (two[0].Fill, two[1].Fill));
    });

    [TestMethod]
    public void VmlValues_AreReadAsVmlWritesThem() => UiThread.Run(() =>
    {
        Assert.AreEqual(0xFF4F81BDu, VmlValues.Color("#4f81bd [3204]"));
        Assert.AreEqual(0xFFFF0000u, VmlValues.Color("red"));
        Assert.AreEqual(0xFF0000CDu, VmlValues.Color("mediumblue"));
        Assert.AreEqual(0xFF808080u, VmlValues.Color("fill darken(128)", 0xFFFFFFFF), "darkened from the fill");
        Assert.AreEqual(0xFFFFFFFFu, VmlValues.Color("#fff"));

        Assert.AreEqual(0.5, VmlValues.Fraction("32768f")!.Value, 1e-9);
        Assert.AreEqual(0.5, VmlValues.Fraction("50%")!.Value, 1e-9);
        Assert.AreEqual(72, VmlValues.Length("1in", 1)!.Value, 1e-9);
        Assert.AreEqual(7.5, VmlValues.Length("10px", 1)!.Value, 1e-9);
        Assert.AreEqual(3, VmlValues.Length("3", 1)!.Value, 1e-9, "a length naming no unit is in the units asked for");
        Assert.AreEqual(90, VmlValues.Angle("5898240fd")!.Value, 1e-9);
    });

    [TestMethod]
    public void WordArt_IsBentBetweenItsGuides_OrHungFromItsOne() => UiThread.Run(() =>
    {
        var medium = AvaloniaMedium.OnThisThread;
        var text = new VmlTextPath("DRAFT", "Arial", false, false, true, "center");

        LayoutShape Line(double x1, double y1, double x2, double y2)
        {
            var line = medium.Outline(evenOdd: false);
            line.Begin(new LayoutPoint(x1, y1), false, false, true);
            line.LineTo(new LayoutPoint(x2, y2));
            return line.Close();
        }

        // Between a top and a bottom guide, the letters' ink spans from one to the other, end to end.
        var between = DrawingTextWarp.Warped(medium, text, [Line(0, 10, 200, 10), Line(0, 60, 200, 60)], 200, 70);
        Assert.IsNotNull(between);
        AssertBounds(new LayoutRect(0, 10, 200, 50), between.Bounds, "stretched between its guides");

        // From one guide, the letters hang below it, along the whole of it.
        var hung = DrawingTextWarp.Warped(medium, text, [Line(0, 10, 200, 10)], 200, 70);
        Assert.IsNotNull(hung);
        Assert.AreEqual(10, hung.Bounds.Y, 0.5, "the text's top runs along the guide");
        Assert.AreEqual(200, hung.Bounds.Width, 0.5, "along the whole of it");
        Assert.IsTrue(hung.Bounds.Height > 10, "its letters hanging below it");
    });

    private static void AssertBounds(LayoutRect expected, LayoutRect actual, string what)
    {
        const double Within = 0.5;
        Assert.IsTrue(Math.Abs(expected.X - actual.X) < Within && Math.Abs(expected.Y - actual.Y) < Within
                      && Math.Abs(expected.Width - actual.Width) < Within && Math.Abs(expected.Height - actual.Height) < Within,
                      $"{what}: expected {expected}, drawn {actual}");
    }
}
