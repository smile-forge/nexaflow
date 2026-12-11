using Nexaflow.Markdown.Hyphenation;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Hyphenation;

/// <summary>
/// Where a word may be hyphenated, by Liang's patterns for its language: the places TeX finds, the words its writers hyphenate by hand, the
/// fewest letters either side of a break, which patterns a language and country take, and none for a language no patterns are carried for.
/// </summary>
[TestClass]
[CoversNode("hyphenation")]
public class HyphenatorTests
{
    private static Hyphenator English => Hyphenator.For("en", "US") ?? throw new AssertFailedException("no American English patterns");

    [TestMethod]
    public void AmericanEnglish_BreaksWhereTeXBreaksIt()
    {
        Assert.AreEqual("hy-phen-ation", English.Hyphenated("hyphenation"));
        Assert.AreEqual("com-puter", English.Hyphenated("computer"), "not before its last two letters: English keeps three after a break");
        Assert.AreEqual("com-put-er", English.Hyphenated("computer", right: 2));
        Assert.AreEqual("Hy-phen-ation", English.Hyphenated("Hyphenation"), "capitals hyphenated as their small letters, written as they were");
    }

    [TestMethod]
    public void AWordHyphenatedByHand_BreaksWhereItsWritersSay()
    {
        Assert.AreEqual("ta-ble", English.Hyphenated("table", left: 2, right: 2), "the exception, not the patterns");
        Assert.AreEqual("present", English.Hyphenated("present"), "written with no break at all");
    }

    [TestMethod]
    public void TheFewestLettersEitherSide_AreKept()
    {
        Assert.IsFalse(English.Points("hyphenation").Any(place => place < 2 || place > "hyphenation".Length - 3), "two before and three after, as English sets");
        Assert.AreEqual("hyphen-ation", English.Hyphenated("hyphenation", left: 4, right: 4));
        Assert.AreEqual(0, English.Points("cat").Count, "a word too short to break");
    }

    [TestMethod]
    public void French_BreaksAsFrenchDoes()
    {
        var french = Hyphenator.For("fr", "FR") ?? throw new AssertFailedException("no French patterns");

        Assert.AreEqual("an-ti-cons-ti-tu-tion-nel-le-ment", french.Hyphenated("anticonstitutionnellement"));
        Assert.AreSame(french, Hyphenator.For("fr", "CA"), "every French is hyphenated alike, by one set of patterns read once");
    }

    [TestMethod]
    public void ALanguageAndCountry_TakeTheirOwnPatterns()
    {
        Assert.AreEqual("en-us", Hyphenator.For("en")!.Language.Patterns, "English with no country, as America writes it");
        Assert.AreEqual("en-gb", Hyphenator.For("en", "GB")!.Language.Patterns);
        Assert.AreEqual("en-gb", Hyphenator.For("en-AU")!.Language.Patterns, "a tag written whole");
        Assert.IsNull(Hyphenator.For("zxx"), "no language");
        Assert.IsNull(Hyphenator.For("ja", "JP"), "a language no patterns are carried for");
    }
}
