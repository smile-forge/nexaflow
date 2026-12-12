using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Markdown.Ast;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// What a PDF written as text is read into: what the pages share, then each page; every object its value and any stream it holds,
/// a stream its operations — every character kept, and whatever is not PDF read past and said to be.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfParserTests : ContentParserContract
{
    /// <summary>A page of text over a form field, as a document is written out to be read.</summary>
    public const string OnePage =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /AcroForm << /Fields [7 0 R] >> >>\nendobj\n"
        + "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n"
        + "%%Page 1\n"
        + "3 0 obj\n<< /Type /Page /MediaBox [0 0 300 200] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>\nendobj\n"
        + "4 0 obj\n<< /Length 59 >>\nstream\nBT /F1 14 Tf 20 150 Td (the peregrine stoops on prey) Tj ET\nendstream\nendobj\n";

    /// <summary>Two pages drawing one shared picture.</summary>
    public const string TwoPages =
        "%NFPDF-1\n%%Shared\n"
        + "6 0 obj\n<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /Held true >>\nendobj\n"
        + "%%Page 1\n3 0 obj\n<< /Type /Page /Contents 4 0 R >>\nendobj\n4 0 obj\n<< >>\nstream\nq 100 0 0 100 0 0 cm /Im1 Do Q\nendstream\nendobj\n"
        + "%%Page 2\n5 0 obj\n<< /Type /Page /Contents 7 0 R >>\nendobj\n7 0 obj\n<< >>\nstream\nq 50 0 0 50 10 10 cm /Im1 Do Q\nendstream\nendobj\n";

    protected override ContentNode Parse(string? source) => PdfParser.Parse(source);

    protected override IEnumerable<(string What, string Source)> Blocks =>
    [
        ("nothing", ""),
        ("a header alone", "%NFPDF-1\n"),
        ("a page", OnePage),
        ("two pages", TwoPages),
        ("a page opened with nothing on it", "%%Page 1\n"),
        ("an object with nothing in it", "1 0 obj\nendobj\n"),
        ("an object never ended", "1 0 obj\n<< /A 1 >>\n2 0 obj\n5\nendobj\n"),
        ("a dictionary never closed", "1 0 obj\n<< /A [1 2\nendobj\n"),
        ("a key with no value", "1 0 obj\n<< /A >>\nendobj\n"),
        ("a key that is not a name", "1 0 obj\n<< 5 /A >>\nendobj\n"),
        ("a string with brackets and escapes", "1 0 obj\n(a (nested) \\) and \\\\ string)\nendobj\n"),
        ("a string never closed", "1 0 obj\n(runs on\nendobj\n%%Page 1\n"),
        ("a string in hex", "1 0 obj\n<48 65 6C6C6F>\nendobj\n"),
        ("hex cut short", "1 0 obj\n<48 6Z>\nendobj\n"),
        ("a reference and numbers that are not one", "1 0 obj\n[2 0 R 3 4 5 -6.5 .5 +1]\nendobj\n"),
        ("names with spellings", "1 0 obj\n<< /A#20B /C /  >>\nendobj\n"),
        ("a stream never ended", "1 0 obj\n<< >>\nstream\n0 0 m 10 10 l S\n%%Page 1\n"),
        ("operands with no operator", "1 0 obj\n<< >>\nstream\n1 2 3\nendstream\nendobj\n"),
        ("an operator alone", "1 0 obj\n<< >>\nstream\nQ\nendstream\nendobj\n"),
        ("text set in pieces", "1 0 obj\n<< >>\nstream\nBT [(A) -120 (W) 30 <0041>] TJ ET\nendstream\nendobj\n"),
        ("a comment in a stream", "1 0 obj\n<< >>\nstream\n% a note\n0 g\nendstream\nendobj\n"),
        ("a picture written into a stream", "1 0 obj\n<< >>\nstream\nBI /W 2 /H 1 /CS /G /BPC 8 ID ÿ\u0000 EI Q\nendstream\nendobj\n"),
        ("a picture saying how long its data is", "1 0 obj\n<< >>\nstream\nBI /W 1 /H 1 /L 4 ID EI\u0001\u0002 EI\nendstream\nendobj\n"),
        ("a picture never given its data", "1 0 obj\n<< >>\nstream\nBI /W 1\nendstream\nendobj\n"),
        ("stray brackets", "1 0 obj\n)]>>\nendobj\n"),
        ("words that are no objects", "hello there\n%%Page 1\nmore\n"),
        ("a trailer with nothing after it", "trailer\n"),
        ("nesting past reading", "1 0 obj\n" + new string('[', 300) + "\nendobj\n"),
        ("line ends of every kind", "1 0 obj\r\n<< >>\rstream\r\n0 g\r\nendstream\rendobj\r\n"),
    ];

    protected override IEnumerable<string> DocumentedBlocks => [OnePage, TwoPages];

    [TestMethod, TestCategory("Unit")]
    public void WhatThePagesShareComesFirst_ThenEachPage()
    {
        var sections = Parse(TwoPages).Children;

        CollectionAssert.AreEqual(new[] { PdfKinds.Shared, PdfKinds.Page, PdfKinds.Page }, sections.Select(section => section.Kind).ToArray());
        Assert.AreEqual("%%Page 2", sections[2].Children[0].Text, "a page opens with its marker");
        Assert.AreEqual(PdfKinds.Marker, sections[0].Children.First(part => part.Kind == PdfKinds.Marker).Kind, "and so does what is shared");
    }

    [TestMethod, TestCategory("Unit")]
    public void AnObjectIsItsNumber_ItsValue_AndTheOperationsOfItsStream()
    {
        var page = Parse(OnePage).Children[1];
        var contents = page.Children.Where(part => part.Kind == PdfKinds.Object).ElementAt(1);

        Assert.AreEqual("4", contents.Part(PdfRoles.ObjectNumber)?.Text);
        Assert.AreEqual(PdfKinds.Dictionary, contents.Part(Roles.Body)?.Kind);

        var operations = contents.SelfAndDescendants().Where(part => part.Kind == PdfKinds.Operation).ToList();
        CollectionAssert.AreEqual(new[] { "BT", "Tf", "Td", "Tj", "ET" },
                                  operations.Select(operation => operation.Children.Last(part => part.Kind == PdfKinds.Operator).Text).ToArray());
        Assert.AreEqual("(the peregrine stoops on prey)", operations[3].Children[0].Text, "an operand, as written");
    }

    [TestMethod, TestCategory("Unit")]
    public void AReferenceIsReadWhereAnObjectIsNamed_AndNumbersAreNumbers()
    {
        var array = Parse("1 0 obj\n[2 0 R 3 4 5]\nendobj\n").SelfAndDescendants().First(part => part.Kind == PdfKinds.Array);
        var values = array.Children.Where(part => part.Role is not (Roles.Trivia or Roles.Open or Roles.Close)).ToList();

        CollectionAssert.AreEqual(new[] { PdfKinds.Reference, Kinds.Number, Kinds.Number, Kinds.Number }, values.Select(value => value.Kind).ToArray());
        Assert.AreEqual("2", values[0].Part(PdfRoles.ObjectNumber)?.Text);
    }

    [TestMethod, TestCategory("Unit")]
    public void ADictionaryIsItsEntries_EachAKeyAndItsValue()
    {
        var dictionary = Parse("1 0 obj\n<< /Type /Font /Widths [1 2] >>\nendobj\n").SelfAndDescendants().First(part => part.Kind == PdfKinds.Dictionary);
        var entries = dictionary.Children.Where(part => part.Kind == PdfKinds.Entry).ToList();

        CollectionAssert.AreEqual(new[] { "/Type", "/Widths" }, entries.Select(entry => entry.Part(PdfRoles.Key)?.Text).ToArray());
        Assert.AreEqual(PdfKinds.Array, entries[1].Part(PdfRoles.Value)?.Kind);
    }

    [TestMethod, TestCategory("Unit")]
    public void APicturesDataIsReadPast_NotAsOperations()
    {
        var image = Parse("1 0 obj\n<< >>\nstream\nBI /W 1 /H 1 /L 4 ID EI\u0001\u0002 EI\nendstream\nendobj\n")
            .SelfAndDescendants().First(part => part.Kind == PdfKinds.InlineImage);

        Assert.AreEqual("EI\u0001\u0002", image.Children.First(part => part.Kind == PdfKinds.ImageData).Text, "the length it says, however it reads");
        Assert.IsNull(image.Trouble);
    }

    [TestMethod, TestCategory("Unit")]
    public void APicturesDataEndsAtTheEIOperatorsFollow_NotAtOneItsBytesSpell()
    {
        // " EI " stands alone inside the bytes, once before bytes past printable, once before a string, once before a word no operator is —
        // and the EI that ends them is set straight after the last with no space before it.
        const string data = "\u0090\u0001 EI \u0002\u00ff EI(\u0003)\u0080 EI Zz 1 \u0004\u0005";
        var image = Parse($"1 0 obj\n<< >>\nstream\nBI /W 1 /H 1 /F /Fl ID {data}EI\nQ 0 0 m\nendstream\nendobj\n")
            .SelfAndDescendants().First(part => part.Kind == PdfKinds.InlineImage);

        Assert.AreEqual(data, image.Children.First(part => part.Kind == PdfKinds.ImageData).Text);
        Assert.IsNull(image.Trouble);
    }

    [TestMethod, TestCategory("Unit")]
    public void ADictionaryOfManyEntries_AnswersEachByItsKey_TheFirstWhereOneIsSaidTwice()
    {
        var entries = string.Concat(Enumerable.Range(0, 40).Select(static n => $"/K{n} {n} "));
        var dictionary = Parse($"1 0 obj\n<< {entries}/K7 99 /A#20B 5 >>\nendobj\n")
            .SelfAndDescendants().First(part => part.Kind == PdfKinds.Dictionary);

        Assert.AreEqual(7, PdfValues.Number(PdfValues.Entry(dictionary, "K7")), "the first said");
        Assert.AreEqual(39, PdfValues.Number(PdfValues.Entry(dictionary, "K39")));
        Assert.AreEqual(5, PdfValues.Number(PdfValues.Entry(dictionary, "A B")), "a key spelled with an escape");
        Assert.IsNull(PdfValues.Entry(dictionary, "K40"));
    }

    [TestMethod, TestCategory("Unit")]
    public void ReadAStretchAtATime_EachStretchIsWhatIsSharedOrOnePage()
    {
        var read = PdfParser.Windowed();
        var stops = new List<int>();

        for (var from = 0; from < TwoPages.Length;)
        {
            var stretch = read(new ContentStretch(ContentDocument.Of(TwoPages), from, TwoPages.Length - from, ends: true, softMaxLength: 1));
            Assert.AreEqual(1, stretch.Tree.Children.Count, "one section a stretch");

            from += stretch.Stopped ?? TwoPages.Length - from;
            stops.Add(from);
        }

        Assert.AreEqual(3, stops.Count);
        Assert.IsTrue(TwoPages[stops[0]..].StartsWith("%%Page 1", StringComparison.Ordinal));
        Assert.IsTrue(TwoPages[stops[1]..].StartsWith("%%Page 2", StringComparison.Ordinal));
    }

    [TestMethod, TestCategory("Unit")]
    public void AStretchCutShortOfItsPage_AsksForMore()
    {
        var cut = TwoPages.IndexOf("%%Page 2", StringComparison.Ordinal) - 3;
        var start = TwoPages.IndexOf("%%Page 1", StringComparison.Ordinal);

        Assert.IsTrue(PdfParser.Windowed()(new ContentStretch(ContentDocument.Of(TwoPages), start, cut - start, ends: false, softMaxLength: 1)).NeedsMore);
    }

    [TestMethod, TestCategory("Unit")]
    public void AnObjectIsReadOnItsOwn_WhereItStands()
    {
        var at = OnePage.IndexOf("5 0 obj", StringComparison.Ordinal);
        var font = PdfParser.ObjectAt(OnePage, at);

        Assert.AreEqual(PdfKinds.Object, font.Kind);
        Assert.AreEqual(at, font.Offset);
        Assert.AreEqual("5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj", font.Print());
    }
}
