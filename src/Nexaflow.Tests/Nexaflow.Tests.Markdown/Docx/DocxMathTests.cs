using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx;

/// <summary>
/// What a Word document's formulas amount to once the docx stages have read them (<see cref="DocxMath"/>): every paragraph of formulas and
/// formula its own node, standing apart or in a line; every part of a formula's structure carrying what its properties say, Word's defaults
/// where they say nothing; every run its look and maths style; all set as the document's settings for formulas say — and the characters
/// coming out of every stage as they went in, however the formula is written.
/// </summary>
[TestClass]
[CoversNode("docx-math")]
public class DocxMathTests
{
    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\" " +
        "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    /// <summary>A package holding a document whose body is <paramref name="body"/>, with settings holding <paramref name="settings"/> where it is said.</summary>
    private static string Package(string body, string? settings = null, string? header = null)
    {
        var text = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                   + $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<w:document {Namespaces}><w:body>{body}</w:body></w:document>";

        if (settings is null && header is null) return text;

        text += DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: false)
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header1.xml\"/>"
                + "</Relationships>";

        if (settings is not null)
            text += DocxPackageText.Header("/word/settings.xml", DocxPartBytes.Utf8, first: false)
                    + $"<w:settings {Namespaces}><m:mathPr>{settings}</m:mathPr></w:settings>";

        if (header is not null)
            text += DocxPackageText.Header("/word/header1.xml", DocxPartBytes.Utf8, first: false) + $"<w:hdr {Namespaces}>{header}</w:hdr>";

        return text;
    }

    private static readonly IAstStage[] Stages = [DocxNaming.Instance, DocxReadPackage.Instance, DocxFormatting.Instance, DocxFields.Instance, DocxMath.Instance];

    /// <summary><paramref name="source"/> read and worked over by the document's stages up to its formulas, each leaving its characters as they were.</summary>
    private static ContentNode Read(string source)
    {
        var tree = DocxParser.Parse(source);
        foreach (var stage in Stages)
        {
            tree = stage.Run(tree);
            Assert.AreEqual(source, tree.Print(), $"{stage.Name} changed the source");
        }

        return tree;
    }

    private static string Paragraph(string inside) => $"<w:p>{inside}</w:p>";

    private static string Formula(string inside) => $"<m:oMath>{inside}</m:oMath>";

    private static string Run(string text, string properties = "") => $"<m:r>{properties}<m:t>{text}</m:t></m:r>";

    private static IEnumerable<T> Found<T>(ContentNode tree) => tree.SelfAndDescendants().OfType<T>();

    private static DocxMathElement Only(ContentNode tree, string local) => Found<DocxMathElement>(tree).Single(element => element.Local == local);

    [TestMethod]
    public void AFormulaInALine_IsItsOwnNode_SetInTheStyleOfALine()
    {
        var tree = Read(Package(Paragraph("<w:r><w:t>Say </w:t></w:r>" + Formula(Run("x")))));

        var formula = Found<DocxMathNode>(tree).Single();
        Assert.AreEqual("oMath", formula.Local);
        Assert.IsFalse(formula.Apart);
        Assert.IsFalse(formula.Display);
        Assert.IsFalse(formula.IsParagraph);
    }

    [TestMethod]
    public void AParagraphOfFormulas_StandsApart_EachFormulaADisplay_JustifiedAsItsPropertiesSay()
    {
        var tree = Read(Package(Paragraph("<m:oMathPara><m:oMathParaPr><m:jc m:val=\"left\"/></m:oMathParaPr>" + Formula(Run("a")) + Formula(Run("b")) + "</m:oMathPara>")));

        var nodes = Found<DocxMathNode>(tree).ToList();
        Assert.AreEqual(3, nodes.Count);
        Assert.IsTrue(nodes[0].IsParagraph);
        Assert.IsTrue(nodes.All(node => node.Apart && node.Display && node.Justification == "left"));
    }

    [TestMethod]
    public void TheDocumentsSettingsForFormulas_AreRead_AndAFormulaApartIsSetInALinesStyleWhereTheySaySo()
    {
        const string settings = "<m:mathFont m:val=\"STIX Two Math\"/><m:brkBin m:val=\"repeat\"/><m:brkBinSub m:val=\"-+\"/><m:smallFrac/>"
                                + "<m:dispDef m:val=\"off\"/><m:lMargin m:val=\"1440\"/><m:rMargin m:val=\"720\"/><m:defJc m:val=\"right\"/>"
                                + "<m:preSp m:val=\"240\"/><m:postSp m:val=\"120\"/><m:interSp m:val=\"60\"/><m:intraSp m:val=\"40\"/>"
                                + "<m:wrapIndent m:val=\"720\"/><m:wrapRight/><m:intLim m:val=\"undOvr\"/><m:naryLim m:val=\"subSup\"/>";

        var tree = Read(Package(Paragraph("<m:oMathPara>" + Formula(Run("x")) + "</m:oMathPara>"), settings));
        var formula = Found<DocxMathNode>(tree).First();
        var read = formula.Settings;

        Assert.AreEqual("STIX Two Math", read.Font);
        Assert.AreEqual("repeat", read.BreakBinary);
        Assert.AreEqual("-+", read.BreakSubtraction);
        Assert.IsTrue(read.SmallFractions);
        Assert.IsFalse(read.DisplayDefaults);
        Assert.AreEqual(72, read.LeftMargin, 1e-9);
        Assert.AreEqual(36, read.RightMargin, 1e-9);
        Assert.AreEqual("right", read.Justification);
        Assert.AreEqual(12, read.Before, 1e-9);
        Assert.AreEqual(6, read.After, 1e-9);
        Assert.AreEqual(3, read.Between, 1e-9);
        Assert.AreEqual(2, read.Within, 1e-9);
        Assert.AreEqual(36, read.WrapIndent, 1e-9);
        Assert.IsTrue(read.WrapRight);
        Assert.AreEqual("undOvr", read.IntegralLimits);
        Assert.AreEqual("subSup", read.NaryLimits);

        Assert.IsTrue(formula.Apart);
        Assert.IsFalse(formula.Display, "a formula apart is set as one in a line where the settings turn display defaults off");
        Assert.AreEqual("right", formula.Justification);
    }

    [TestMethod]
    public void WithoutSettings_FormulasAreSetAsWordSetsADocumentItMakes()
    {
        var formula = Found<DocxMathNode>(Read(Package(Paragraph(Formula(Run("x")))))).Single();

        Assert.AreEqual(DocxMathSettings.Usual, formula.Settings);
        Assert.AreEqual("Cambria Math", formula.Settings.Font);
        Assert.AreEqual("centerGroup", formula.Settings.Justification);
        Assert.AreEqual("subSup", formula.Settings.IntegralLimits);
        Assert.AreEqual("undOvr", formula.Settings.NaryLimits);
    }

    [TestMethod]
    public void ARun_CarriesItsMathsStyle_AndTheLookItsTextPropertiesComeTo()
    {
        var properties = "<m:rPr><m:scr m:val=\"double-struck\"/><m:sty m:val=\"bi\"/><m:lit/><m:brk m:alnAt=\"2\"/><m:aln/></m:rPr>"
                         + "<w:rPr><w:sz w:val=\"28\"/><w:color w:val=\"FF0000\"/></w:rPr>";
        var tree = Read(Package(Paragraph(Formula(Run("R", properties) + Run("if", "<m:rPr><m:nor/></m:rPr>") + Run("y")))));

        var runs = Found<DocxMathRun>(tree).ToList();
        Assert.AreEqual(3, runs.Count);

        Assert.AreEqual(new DocxMathRunStyle("bi", "double-struck", false, true, true, 2, true), runs[0].Style);
        Assert.AreEqual(14.0, runs[0].Look.Size);
        Assert.AreEqual(0xFFFF0000u, runs[0].Look.Color?.Rgb);

        Assert.IsTrue(runs[1].Style.Normal);
        Assert.AreEqual(DocxMathRunStyle.Usual, runs[2].Style);
    }

    [TestMethod]
    public void EachPartOfAFormulasStructure_CarriesWhatItsPropertiesSay()
    {
        var body = Formula(
            "<m:f><m:fPr><m:type m:val=\"skw\"/></m:fPr><m:num>" + Run("1") + "</m:num><m:den>" + Run("2") + "</m:den></m:f>"
            + "<m:rad><m:radPr><m:degHide/></m:radPr><m:deg/><m:e>" + Run("x") + "</m:e></m:rad>"
            + "<m:nary><m:naryPr><m:chr m:val=\"\u2211\"/><m:limLoc m:val=\"subSup\"/><m:grow/><m:subHide m:val=\"1\"/></m:naryPr><m:sub/><m:sup>" + Run("n") + "</m:sup><m:e>" + Run("k") + "</m:e></m:nary>"
            + "<m:sSub><m:e>" + Run("a") + "</m:e><m:sub>" + Run("i") + "</m:sub></m:sSub>"
            + "<m:sSup><m:e>" + Run("a") + "</m:e><m:sup>" + Run("2") + "</m:sup></m:sSup>"
            + "<m:sSubSup><m:sSubSupPr><m:alnScr/></m:sSubSupPr><m:e>" + Run("a") + "</m:e><m:sub>" + Run("i") + "</m:sub><m:sup>" + Run("2") + "</m:sup></m:sSubSup>"
            + "<m:sPre><m:sub>" + Run("1") + "</m:sub><m:sup>" + Run("2") + "</m:sup><m:e>" + Run("X") + "</m:e></m:sPre>"
            + "<m:d><m:dPr><m:begChr m:val=\"[\"/><m:endChr m:val=\"\"/><m:sepChr m:val=\";\"/><m:grow m:val=\"0\"/><m:shp m:val=\"match\"/></m:dPr><m:e>" + Run("a") + "</m:e><m:e>" + Run("b") + "</m:e></m:d>"
            + "<m:acc><m:accPr><m:chr m:val=\"\u0303\"/></m:accPr><m:e>" + Run("x") + "</m:e></m:acc>"
            + "<m:bar><m:barPr><m:pos m:val=\"top\"/></m:barPr><m:e>" + Run("z") + "</m:e></m:bar>"
            + "<m:box><m:boxPr><m:opEmu/><m:diff/><m:brk/></m:boxPr><m:e>" + Run("=") + "</m:e></m:box>"
            + "<m:borderBox><m:borderBoxPr><m:hideTop/><m:strikeBLTR/></m:borderBoxPr><m:e>" + Run("q") + "</m:e></m:borderBox>"
            + "<m:groupChr><m:groupChrPr><m:chr m:val=\"\u23DE\"/><m:pos m:val=\"top\"/><m:vertJc m:val=\"bot\"/></m:groupChrPr><m:e>" + Run("abc") + "</m:e></m:groupChr>"
            + "<m:limLow><m:e>" + Run("lim") + "</m:e><m:lim>" + Run("n") + "</m:lim></m:limLow>"
            + "<m:limUpp><m:e>" + Run("x") + "</m:e><m:lim>" + Run("y") + "</m:lim></m:limUpp>"
            + "<m:func><m:fName>" + Run("sin", "<m:rPr><m:sty m:val=\"p\"/></m:rPr>") + "</m:fName><m:e>" + Run("x") + "</m:e></m:func>"
            + "<m:eqArr><m:eqArrPr><m:baseJc m:val=\"top\"/><m:maxDist/><m:rSpRule m:val=\"3\"/><m:rSp m:val=\"240\"/></m:eqArrPr><m:e>" + Run("x&amp;=1") + "</m:e><m:e>" + Run("y&amp;=2") + "</m:e></m:eqArr>"
            + "<m:phant><m:phantPr><m:show m:val=\"0\"/><m:zeroWid/><m:transp/></m:phantPr><m:e>" + Run("w") + "</m:e></m:phant>"
            + "<m:m><m:mPr><m:baseJc m:val=\"bot\"/><m:plcHide/><m:rSpRule m:val=\"1\"/><m:cGpRule m:val=\"3\"/><m:cGp m:val=\"360\"/><m:cSp m:val=\"120\"/>"
            + "<m:mcs><m:mc><m:mcPr><m:count m:val=\"2\"/><m:mcJc m:val=\"left\"/></m:mcPr></m:mc><m:mc><m:mcPr><m:mcJc m:val=\"right\"/></m:mcPr></m:mc></m:mcs></m:mPr>"
            + "<m:mr><m:e>" + Run("1") + "</m:e><m:e>" + Run("2") + "</m:e><m:e>" + Run("3") + "</m:e></m:mr></m:m>");

        var tree = Read(Package(Paragraph(body)));

        Assert.AreEqual(new DocxMathFraction("skw"), Only(tree, "f").Construct);
        Assert.AreEqual(new DocxMathRadical(true), Only(tree, "rad").Construct);
        Assert.AreEqual(new DocxMathNary("\u2211", "subSup", true, true, false), Only(tree, "nary").Construct);
        Assert.AreEqual(new DocxMathScripts("sSub", false), Only(tree, "sSub").Construct);
        Assert.AreEqual(new DocxMathScripts("sSup", false), Only(tree, "sSup").Construct);
        Assert.AreEqual(new DocxMathScripts("sSubSup", true), Only(tree, "sSubSup").Construct);
        Assert.AreEqual(new DocxMathScripts("sPre", false), Only(tree, "sPre").Construct);
        Assert.AreEqual(new DocxMathDelimiter("[", "", ";", false, true), Only(tree, "d").Construct);
        Assert.AreEqual(new DocxMathAccent("\u0303"), Only(tree, "acc").Construct);
        Assert.AreEqual(new DocxMathBar(true), Only(tree, "bar").Construct);
        Assert.AreEqual(new DocxMathBox(true, false, true, false, true), Only(tree, "box").Construct);
        Assert.AreEqual(new DocxMathBorderBox(true, false, false, false, false, false, true, false), Only(tree, "borderBox").Construct);
        Assert.AreEqual(new DocxMathGroupCharacter("\u23DE", "top", "bot"), Only(tree, "groupChr").Construct);
        Assert.AreEqual(new DocxMathLimit(true), Only(tree, "limLow").Construct);
        Assert.AreEqual(new DocxMathLimit(false), Only(tree, "limUpp").Construct);
        Assert.AreEqual(DocxMathFunction.Instance, Only(tree, "func").Construct);
        Assert.AreEqual(new DocxMathEquationArray("top", true, false, 3, 240), Only(tree, "eqArr").Construct);
        Assert.AreEqual(new DocxMathPhantom(false, true, false, false, true), Only(tree, "phant").Construct);
        Assert.AreEqual(new DocxMathMatrix("bot", true, 1, 0, 3, 360, 6, new DocxMathColumns(["left", "left", "right"])), Only(tree, "m").Construct);
        Assert.AreEqual(DocxMathMatrixRow.Instance, Only(tree, "mr").Construct);

        var arguments = Found<DocxMathElement>(tree).Select(element => element.Construct).OfType<DocxMathArgument>().Select(argument => argument.Name).ToHashSet();
        CollectionAssert.IsSubsetOf(new[] { "e", "num", "den", "deg", "sub", "sup", "lim", "fName" }, arguments.ToList());
    }

    [TestMethod]
    public void WhatAPartsPropertiesLeaveUnsaid_IsWhatWordSetsItWith()
    {
        var body = Formula("<m:f><m:num/><m:den/></m:f><m:rad><m:deg/><m:e/></m:rad><m:nary><m:sub/><m:sup/><m:e/></m:nary><m:d><m:e/></m:d>"
                           + "<m:acc><m:e/></m:acc><m:bar><m:e/></m:bar><m:groupChr><m:e/></m:groupChr><m:phant><m:e/></m:phant>"
                           + "<m:eqArr><m:e/></m:eqArr><m:m><m:mr><m:e/></m:mr></m:m><m:box><m:e/></m:box>");
        var tree = Read(Package(Paragraph(body)));

        Assert.AreEqual(new DocxMathFraction("bar"), Only(tree, "f").Construct);
        Assert.AreEqual(new DocxMathRadical(false), Only(tree, "rad").Construct);
        Assert.AreEqual(new DocxMathNary("\u222B", null, false, false, false), Only(tree, "nary").Construct);
        Assert.AreEqual(new DocxMathDelimiter("(", ")", "|", true, false), Only(tree, "d").Construct);
        Assert.AreEqual(new DocxMathAccent("\u0302"), Only(tree, "acc").Construct);
        Assert.AreEqual(new DocxMathBar(false), Only(tree, "bar").Construct);
        Assert.AreEqual(new DocxMathGroupCharacter("\u23DF", "bot", "bot"), Only(tree, "groupChr").Construct);
        Assert.AreEqual(new DocxMathPhantom(true, false, false, false, false), Only(tree, "phant").Construct);
        Assert.AreEqual(new DocxMathEquationArray("center", false, false, 0, 0), Only(tree, "eqArr").Construct);
        Assert.AreEqual(new DocxMathMatrix("center", false, 0, 0, 0, 0, 0, DocxMathColumns.None), Only(tree, "m").Construct);
        Assert.AreEqual(new DocxMathBox(false, false, false, false, false), Only(tree, "box").Construct);
    }

    [TestMethod]
    public void AnArgumentsSize_AndAPartsControlProperties_AreRead()
    {
        var body = Formula("<m:f><m:fPr><m:ctrlPr><w:rPr><w:sz w:val=\"40\"/><w:color w:val=\"0000FF\"/></w:rPr></m:ctrlPr></m:fPr>"
                           + "<m:num><m:argPr><m:argSz m:val=\"-1\"/></m:argPr>" + Run("1") + "</m:num><m:den>" + Run("2") + "</m:den></m:f>");
        var tree = Read(Package(Paragraph(body)));

        var fraction = Only(tree, "f");
        Assert.AreEqual(20.0, fraction.Control.Size);
        Assert.AreEqual(0xFF0000FFu, fraction.Control.Color?.Rgb);

        var numerator = Only(tree, "num");
        Assert.AreEqual(new DocxMathArgument("num", -1), numerator.Construct);
        Assert.AreEqual(fraction.Control, numerator.Control, "an argument's marks are set in what the part holding it says");
    }

    [TestMethod]
    public void AFormulasRunsTakeTheirParagraphsStyle()
    {
        var styles = DocxPackageText.Header("/word/styles.xml", DocxPartBytes.Utf8, first: false)
                     + $"<w:styles {Namespaces}><w:style w:type=\"paragraph\" w:styleId=\"Big\"><w:rPr><w:sz w:val=\"36\"/></w:rPr></w:style></w:styles>";
        var relationships = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: false)
                            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
                            + "</Relationships>";

        var source = Package("<w:p><w:pPr><w:pStyle w:val=\"Big\"/></w:pPr>" + Formula(Run("x")) + "</w:p>") + relationships + styles;
        var tree = Read(source);

        Assert.AreEqual(18.0, Found<DocxMathRun>(tree).Single().Look.Size);
        Assert.AreEqual(18.0, Found<DocxMathNode>(tree).Single().Look.Size);
    }

    [TestMethod]
    public void FormulasInEveryStory_AreWorkedOut_HeadersAndTextBoxesAmongThem()
    {
        var box = "<w:r><w:drawing><wps:wsp><wps:txbx><w:txbxContent>" + Paragraph(Formula(Run("t"))) + "</w:txbxContent></wps:txbx></wps:wsp></w:drawing></w:r>";
        var tree = Read(Package(Paragraph(box), settings: "", header: Paragraph(Formula(Run("h")))));

        var formulas = Found<DocxMathNode>(tree).ToList();
        Assert.AreEqual(2, formulas.Count, "the formula in the text box, and the one in the header");
        Assert.AreEqual(2, Found<DocxMathRun>(tree).Count());
    }

    [TestMethod]
    public void WhatIsWorkedOutOfAFormula_TellsTwoBlocksWrittenAlikeApart_WhereTheSettingsDiffer()
    {
        static object? WorkedOut(string source)
        {
            var tree = DocxBlocks.Instance.Run(Read(source));
            var block = tree.Children.Single(child => child is DocxParagraph);
            return block.SelfAndDescendants().Single(node => node.Role == DocxBlocks.WorkedOut).Held;
        }

        var body = Paragraph(Formula(Run("x")));
        Assert.AreEqual(WorkedOut(Package(body, "<m:smallFrac/>")), WorkedOut(Package(body, "<m:smallFrac/>")));
        Assert.AreNotEqual(WorkedOut(Package(body, "<m:smallFrac/>")), WorkedOut(Package(body, "<m:dispDef m:val=\"0\"/>")));
    }

    [TestMethod]
    public void AFormulaWrittenWrong_IsReadWithoutThrowing_AndItsCharactersAreKept()
    {
        string[] wrong =
        [
            Paragraph("<m:oMath><m:f><m:num>" + Run("1")),
            Paragraph("<m:oMath><m:f><m:fPr><m:type m:val=\"nonsense\"/></m:fPr></m:f></m:oMath>"),
            Paragraph("<m:oMath><m:nary><m:naryPr><m:chr/><m:limLoc m:val=\"sideways\"/></m:naryPr></m:nary></m:oMath>"),
            Paragraph("<m:oMath><m:d><m:dPr><m:begChr m:val=\"\"/><m:endChr m:val=\"\"/></m:dPr></m:d></m:oMath>"),
            Paragraph("<m:oMath><m:m><m:mPr><m:mcs><m:mc><m:mcPr><m:count m:val=\"-4\"/></m:mcPr></m:mc></m:mcs></m:mPr></m:m></m:oMath>"),
            Paragraph("<m:oMath><m:r><m:rPr><m:brk m:alnAt=\"x\"/><m:sty m:val=\"q\"/></m:rPr><m:t>&amp;&lt;&#x1D465;</m:t></m:r></m:oMath>"),
            Paragraph("<m:oMathPara><m:oMathParaPr><m:jc m:val=\"middle\"/></m:oMathParaPr><m:oMath></m:oMathPara>"),
            Paragraph("<m:oMath><m:sSup><m:sup><m:sSup><m:sup>" + Run("2") + "</m:sup></m:sSup></m:sup></m:sSup></m:oMath>"),
            Paragraph("<m:oMath></m:r></m:oMath>"),
            "<m:oMath>" + Run("loose") + "</m:oMath>",
        ];

        foreach (var body in wrong)
        {
            var tree = Read(Package(body));
            Assert.IsNotNull(tree, body);
        }

        var stray = Found<DocxMathElement>(Read(Package(wrong[1]))).Single(element => element.Local == "f");
        Assert.AreEqual(new DocxMathFraction("bar"), stray.Construct, "a type no fraction has reads as Word's usual one");
    }
}
