using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Diagrams;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Layout.Docx.Diagrams;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx;

/// <summary>
/// A diagram — SmartArt — worked out from its data and layout definition and laid as its layout says: a constraint saying only that shapes are
/// alike sets none of them, a pyramid's levels stand in the rows its composites hold, a point's text is set once, and what the stage worked out
/// is kept while the diagram's parts read as they did. Laid with every text taken to fit, so what is held is the layout's alone.
/// </summary>
[TestClass]
[CoversNode("docx-smartart")]
public class DocxSmartArtTests
{
    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
    private const string Dgm = "xmlns:dgm=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\"";
    private const string A = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";
    private const string R = "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    /// <summary>A document drawing one diagram, whose data holds <paramref name="words"/> as its points and whose layout is <paramref name="layout"/>.</summary>
    private static string Package(string layout, params string[] words) =>
        DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + $"<Relationship Id=\"rId1\" Type=\"{Relationships}diagramData\" Target=\"diagrams/data1.xml\"/>"
        + $"<Relationship Id=\"rId2\" Type=\"{Relationships}diagramLayout\" Target=\"diagrams/layout1.xml\"/>"
        + "</Relationships>"
        + DocxPackageText.Header("/word/diagrams/data1.xml", DocxPartBytes.Utf8, first: false)
        + $"<dgm:dataModel {Dgm} {A}><dgm:ptLst><dgm:pt modelId=\"0\" type=\"doc\"/>"
        + string.Concat(words.Select((said, at) => $"<dgm:pt modelId=\"{at + 1}\"><dgm:t><a:bodyPr/><a:p><a:r><a:t>{said}</a:t></a:r></a:p></dgm:t></dgm:pt>"))
        + "</dgm:ptLst><dgm:cxnLst>"
        + string.Concat(words.Select((_, at) => $"<dgm:cxn modelId=\"c{at + 1}\" srcId=\"0\" destId=\"{at + 1}\" srcOrd=\"{at}\" destOrd=\"0\"/>"))
        + "</dgm:cxnLst></dgm:dataModel>"
        + DocxPackageText.Header("/word/diagrams/layout1.xml", DocxPartBytes.Utf8, first: false)
        + layout
        + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:document {W}><w:body><w:p><w:r><w:drawing>"
        + "<wp:inline xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\"><wp:extent cx=\"5486400\" cy=\"3200400\"/>"
        + $"<wp:docPr id=\"1\" name=\"Diagram 1\"/><a:graphic {A}><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/diagram\">"
        + $"<dgm:relIds {Dgm} {R} r:dm=\"rId1\" r:lo=\"rId2\"/></a:graphicData></a:graphic></wp:inline>"
        + "</w:drawing></w:r></w:p></w:body></w:document>";

    /// <summary>
    /// A process: the points in a line, each a rounded box whose height its own constraint makes six tenths of its width — under a root that says
    /// only that the boxes are as tall as each other.
    /// </summary>
    private static readonly string Process =
        $"<dgm:layoutDef {Dgm}><dgm:layoutNode name=\"root\"><dgm:alg type=\"lin\"/><dgm:shape/><dgm:presOf/>"
        + "<dgm:constrLst><dgm:constr type=\"w\" for=\"ch\" ptType=\"node\" refType=\"w\"/><dgm:constr type=\"h\" for=\"ch\" ptType=\"node\" op=\"equ\"/></dgm:constrLst>"
        + "<dgm:forEach axis=\"ch\" ptType=\"node\"><dgm:layoutNode name=\"node\"><dgm:alg type=\"tx\"/><dgm:shape type=\"roundRect\"/><dgm:presOf axis=\"self\"/>"
        + "<dgm:constrLst><dgm:constr type=\"h\" refType=\"w\" fact=\"0.6\"/></dgm:constrLst></dgm:layoutNode></dgm:forEach>"
        + "</dgm:layoutNode></dgm:layoutDef>";

    /// <summary>
    /// A pyramid as Office writes its basic one: each point a row — a composite holding the level's trapezoid and the text over it, placed by
    /// constraints only the pyramid stands in for, a millimetre each.
    /// </summary>
    private static readonly string Pyramid =
        $"<dgm:layoutDef {Dgm}><dgm:layoutNode name=\"root\"><dgm:alg type=\"pyra\"><dgm:param type=\"linDir\" val=\"fromT\"/>"
        + "<dgm:param type=\"pyraAcctBkgdNode\" val=\"acctBkgd\"/><dgm:param type=\"pyraAcctTxNode\" val=\"acctTx\"/><dgm:param type=\"pyraLvlNode\" val=\"level\"/></dgm:alg>"
        + "<dgm:shape/><dgm:presOf/>"
        + "<dgm:forEach axis=\"ch\" ptType=\"node\"><dgm:layoutNode name=\"row\"><dgm:alg type=\"composite\"/><dgm:shape/><dgm:presOf/>"
        + "<dgm:constrLst><dgm:constr type=\"ctrX\" for=\"ch\" forName=\"level\" val=\"1\"/><dgm:constr type=\"ctrY\" for=\"ch\" forName=\"level\" val=\"1\"/>"
        + "<dgm:constr type=\"w\" for=\"ch\" forName=\"level\" val=\"1\"/><dgm:constr type=\"h\" for=\"ch\" forName=\"level\" val=\"1\"/>"
        + "<dgm:constr type=\"ctrX\" for=\"ch\" forName=\"levelTx\" val=\"1\"/><dgm:constr type=\"ctrY\" for=\"ch\" forName=\"levelTx\" val=\"1\"/>"
        + "<dgm:constr type=\"w\" for=\"ch\" forName=\"levelTx\" val=\"1\"/><dgm:constr type=\"h\" for=\"ch\" forName=\"levelTx\" val=\"1\"/></dgm:constrLst>"
        + "<dgm:layoutNode name=\"level\"><dgm:alg type=\"sp\"/><dgm:shape type=\"trapezoid\"/><dgm:presOf axis=\"self\"/></dgm:layoutNode>"
        + "<dgm:layoutNode name=\"levelTx\"><dgm:alg type=\"tx\"/><dgm:shape type=\"rect\" hideGeom=\"1\"/><dgm:presOf axis=\"self\"/></dgm:layoutNode>"
        + "</dgm:layoutNode></dgm:forEach></dgm:layoutNode></dgm:layoutDef>";

    [TestMethod]
    public void AConstraintSayingOnlyThatShapesAreAlike_SetsNone_SoEachKeepsTheSizeItsOwnConstraintGives()
    {
        var laid = Laid(Package(Process, "One", "Two", "Three"));
        var boxes = laid.SelfAndDescendants().Where(shape => shape.Node.Name == "node").ToList();

        Assert.AreEqual(3, boxes.Count);
        foreach (var box in boxes)
        {
            Assert.IsTrue(box.Height > 0, "a box is as tall as its own constraint makes it, not the nought nothing was written as");
            Assert.AreEqual(box.Width * 0.6, box.Height, 0.5, "six tenths of its width, as its own constraint says");
        }

        Assert.AreEqual(1, boxes.Select(box => Math.Round(box.Height, 3)).Distinct().Count(), "and every box as tall as the others");
    }

    [TestMethod]
    public void APyramidsLevels_StandInTheRowsItsCompositesHold_EachWiderThanTheOneAbove()
    {
        var laid = Laid(Package(Pyramid, "top", "middle", "bottom"));
        var levels = laid.SelfAndDescendants().Where(shape => shape.Node.Name == "level").OrderBy(level => level.Y).ToList();

        Assert.AreEqual(3, levels.Count);
        for (var at = 0; at < levels.Count; at++)
        {
            Assert.AreEqual(laid.Height / 3, levels[at].Height, 0.5, "each level a third of the pyramid's height, not the millimetre its row's constraints hold its place with");
            if (at > 0) Assert.IsTrue(levels[at].Width > levels[at - 1].Width, "each level wider than the one above it");
            if (at > 0) Assert.AreEqual(levels[at - 1].Bottom, levels[at].Y, 0.5, "and standing on it");
        }

        Assert.AreEqual(laid.Width, levels[^1].Width, 0.5, "the foot as wide as the pyramid");
    }

    [TestMethod]
    public void APointPresentedByAShapeAndTheTextOverIt_IsSetOnce_InTheTextsBox()
    {
        var laid = Laid(Package(Pyramid, "top", "middle", "bottom"));

        foreach (var row in laid.Children)
        {
            var level = row.Children.Single(shape => shape.Node.Name == "level");
            var text = row.Children.Single(shape => shape.Node.Name == "levelTx");

            Assert.IsFalse(level.Shows, "the trapezoid draws no words of its own");
            Assert.IsTrue(text.Shows, "the text over it sets them");

            var (x, y, width, height) = level.GeometryTextBox();
            Assert.AreEqual(x, text.X, 0.001, "in the box the trapezoid sets text in");
            Assert.AreEqual(y, text.Y, 0.001);
            Assert.AreEqual(width, text.Width, 0.001);
            Assert.AreEqual(height, text.Height, 0.001);
            Assert.IsTrue(text.Width < level.Width, "narrower than the trapezoid, clear of its sloping sides");
        }
    }

    [TestMethod]
    public void ADiagramWhosePartsReadAsTheyDid_IsTheDiagramWorkedOutBefore()
    {
        var memory = new StageMemory();
        var parse = DocxParser.Parsing();
        var package = Package(Process, "One", "Two", "Three");

        var before = Use(Worked(parse(package).Tree, memory));
        var again = Use(Worked(parse(package.Replace("<w:p><w:r><w:drawing>", "<w:p><w:r><w:t>Typed</w:t></w:r><w:r><w:drawing>")).Tree, memory));
        var changed = Use(Worked(parse(package.Replace(">Two<", ">Twice<")).Tree, memory));

        Assert.AreSame(before.Diagram, again.Diagram, "a keystroke outside the diagram works nothing of it out again");
        Assert.AreNotSame(before.Diagram, changed.Diagram, "a word of its data written in is worked out again");
        Assert.AreNotEqual(before.WorkedOut, changed.WorkedOut, "and the block drawing it is not the block it was");
    }

    /// <summary>The stages a diagram is worked out by, in the language's order — keeping their work in <paramref name="memory"/>, where there is one.</summary>
    private static ContentNode Worked(ContentNode tree, StageMemory? memory)
    {
        IAstStage[] stages = [new DocxNaming(memory), new DocxReadPackage(memory), new DocxFormatting(memory), new DocxDrawings(null, memory), new DocxDiagrams(memory)];
        foreach (var stage in stages) tree = stage.Run(tree);
        return tree;
    }

    private static DocxDiagramUse Use(ContentNode tree) => tree.SelfAndDescendants().OfType<DocxDiagramUse>().Single();

    /// <summary>The one diagram <paramref name="package"/> draws, worked out and laid 400 by 240 points.</summary>
    private static SmartArtLaid Laid(string package)
    {
        var diagram = Use(Worked(DocxParser.Parsing()(package).Tree, null)).Diagram;
        Assert.IsNotNull(diagram.Presentation, "the layout definition makes a presentation of the data");
        Assert.IsNotNull(diagram.Data);

        return new SmartArtLayingOut(diagram.Presentation, diagram.Data, new EveryTextFits()).Lay(400, 240);
    }

    /// <summary>Every shape's text taken to fit as it is, so a test holds what the layout places, not what text measures.</summary>
    private sealed class EveryTextFits : ISmartArtTextFit
    {
        public bool Fits(SmartArtLaid laid) => true;

        public double Needed(SmartArtLaid laid) => 0;
    }
}
