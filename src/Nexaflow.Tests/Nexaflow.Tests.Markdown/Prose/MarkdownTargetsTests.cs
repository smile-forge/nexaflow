using System.Collections.Generic;
using System.IO;
using System.Linq;



using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Prose;

/// <summary>
/// What a markdown document defines for its links — where a link by name goes, what an abbreviation stands for, what a heading
/// is called — is found by working the document over (<see cref="WithTargets"/>), and the links naming it are read with it
/// (<see cref="WithReferences"/>). The parse reads each block on its own, and knows none of it.
/// </summary>
[TestClass]
public class MarkdownTargetsTests
{
    private const string Defined = "\n\n[ref]: https://example.org\n[One Two]: https://two.org\n";

    [TestMethod]
    [CoversNode("reference-links")]
    public void TheParse_HoldsALinkByName_AsTheWordsItWasWrittenIn()
    {
        var read = MarkdownParser.Parsing()("see [one][ref]\n\n[ref]: https://example.org\n").Tree;

        Assert.IsFalse(Links(read).Any(), "The parse read a link by a name it was never told.");
    }

    [TestMethod]
    [CoversNode("reference-links")]
    public void AUnitsTargets_SayWhatItDefines_AnswerFromTheDocument_AndRememberWhatWasAsked()
    {
        var document = new LinkTargets();
        document.Report(100, [new LinkTarget(MarkdownKinds.Reference, "a", "/a", 10), new LinkTarget(MarkdownKinds.Abbreviation, "HTML", "markup", 60)]);

        var unit = new LinkTargets(document);
        unit.Report(20, [new LinkTarget(MarkdownKinds.Reference, "b", "/b", 5)]);

        Assert.AreEqual("/a", unit.Named(MarkdownKinds.Reference, "a")?.Meaning, "a unit is answered from the whole document");
        Assert.AreEqual(1, unit.Every(MarkdownKinds.Abbreviation).Count());
        CollectionAssert.AreEqual(new[] { "b" }, unit.Defined.Select(target => target.Name).ToArray(), "and says only what it defines itself");
        Assert.IsTrue(unit.Answered());

        document.Report(130, [new LinkTarget(MarkdownKinds.Reference, "a", "/a", 40), new LinkTarget(MarkdownKinds.Abbreviation, "HTML", "markup", 90)]);
        Assert.IsTrue(unit.Answered(), "moved along by writing before them, the definitions mean what they did");

        document.Report(130, [new LinkTarget(MarkdownKinds.Reference, "a", "/elsewhere", 40), new LinkTarget(MarkdownKinds.Abbreviation, "HTML", "markup", 90)]);
        Assert.IsFalse(unit.Answered(), "defined again, a name the unit asked about does not");
    }

    [TestMethod]
    [CoversNode("reference-links")]
    public void ALinkByName_GoesWhereItsDefinitionSays_WhereverTheDefinitionIsWritten()
    {
        foreach (var source in new[]
        {
            "see [one][ref]\n\n[ref]: https://example.org\n",
            "[ref]: https://example.org\n\nsee [one][ref]\n",
            "[ref]: https://example.org\nsee [one][ref]\n",
            "see [one][ref]\n\n- an item\n\n  [ref]: https://example.org\n",
        })
        {
            var link = Links(Worked(source)).Single();

            Assert.AreEqual("https://example.org", MarkdownLinks.Goes(link), source);
            Assert.AreEqual("[one][ref]", link.Print(), source);
        }
    }

    [TestMethod]
    [CoversNode("reference-links")]
    public void EveryWayOfNamingADefinition_IsALink_AndAPictureIsToo()
    {
        foreach (var (written, kind, goes) in new[]
        {
            ("[words][ref]", Kinds.Link, "https://example.org"),
            ("[ref][]", Kinds.Link, "https://example.org"),
            ("[ref]", Kinds.Link, "https://example.org"),
            ("[REF]", Kinds.Link, "https://example.org"),
            ("[one   two]", Kinds.Link, "https://two.org"),
            ("[*some* words][ref]", Kinds.Link, "https://example.org"),
            ("![a picture][ref]", MarkdownKinds.Image, "https://example.org"),
        })
        {
            var source = $"before {written} after" + Defined;
            var tree = Worked(source);
            var link = Links(tree).Single();

            Assert.AreEqual(kind, link.Kind, written);
            Assert.AreEqual(goes, MarkdownLinks.Goes(link), written);
            Assert.AreEqual(written, link.Print(), written);
            Assert.AreEqual(source, tree.Print(), written);
        }
    }

    [TestMethod]
    [CoversNode("reference-links")]
    public void BracketsNamingNothingDefined_StayTheWordsTheyWere()
    {
        // A name follows the second, so it is a link by that name or nothing — never one by its own words.
        foreach (var written in new[] { "[words][nothing]", "[nothing]", "[ref][nothing]", "[] and [ ]", "[unclosed" })
        {
            var source = $"before {written} after" + Defined;
            var tree = Worked(source);

            Assert.IsFalse(Links(tree).Any(), written);
            Assert.AreEqual(source, tree.Print(), written);
        }
    }

    [TestMethod]
    [CoversNode("reference-links")]
    public void ALinkHoldsNoLink_ButBracketsRoundOneAreWords()
    {
        var tree = Worked("see [a [ref] b] here" + Defined);
        var link = Links(tree).Single();

        Assert.AreEqual("[ref]", link.Print());
    }

    [TestMethod]
    [CoversNode("abbreviations")]
    public void AnAbbreviation_IsKnownWhereverItIsDefined_AsAWholeWordOnly()
    {
        var tree = Worked("HTML is a thing, and so is HTML. XHTML is not, nor HTMLs, nor `HTML`.\n\n*[HTML]: HyperText Markup Language\n");

        var said = tree.SelfAndDescendants().Where(node => node is { Kind: MarkdownKinds.Abbreviation, Role: Roles.Element }).ToList();

        Assert.AreEqual(2, said.Count);
        foreach (var one in said)
        {
            Assert.AreEqual("HTML", one.Print());
            Assert.AreEqual("HyperText Markup Language", one.HeldAs(Roles.Tip));
        }
    }

    [TestMethod]
    [CoversNode("reference-links")]
    public void ADefinition_IsPutBackWhereItWasWritten_AndSaidInTheOrderWritten_TheFirstOfANameStanding()
    {
        const string Source = "words\n\n[b]: /b\n[a]: /a\n\nmore\n\n[A]: /second\n";
        var targets = new LinkTargets();
        var tree = Worked(Source, targets);

        var written = ContentPart.Of(tree).SelfAndDescendants().Where(part => part is { Kind: MarkdownKinds.Reference, Role: Roles.Trivia }).ToList();

        CollectionAssert.AreEqual(new[] { "[b]: /b\n", "[a]: /a\n", "[A]: /second\n" }, written.Select(part => part.Print()).ToArray());
        CollectionAssert.AreEqual(new[] { Source.IndexOf("[b]"), Source.IndexOf("[a]"), Source.IndexOf("[A]") },
                                  written.Select(part => part.Start).ToArray());
        Assert.AreEqual("/a", targets.Named(MarkdownKinds.Reference, WithTargets.Label("a"))?.Meaning);
    }

    /// <summary><paramref name="source"/> read, and worked over as a document's links are.</summary>
    private static ContentNode Worked(string source, LinkTargets? targets = null)
    {
        targets ??= new LinkTargets();

        return new AstPipeline(new WithTargets(targets), new WithReferences(targets)).Run(MarkdownParser.Parsing()(source).Tree);
    }

    private static IEnumerable<ContentNode> Links(ContentNode tree) =>
        tree.SelfAndDescendants().Where(node => node is { Kind: Kinds.Link or MarkdownKinds.Image, Role: Roles.Element });
}
