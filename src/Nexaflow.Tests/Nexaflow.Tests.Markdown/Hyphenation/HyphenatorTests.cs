using Nexaflow.Markdown.Hyphenation;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Hyphenation;

/// <summary>
/// Where a word may be hyphenated, by Liang's patterns for its language: the places TeX finds, the words its writers hyphenate by hand, the
/// fewest letters either side of a break, which patterns a language and country take, and none for a language no patterns are carried for;
/// and the images the build compiles the patterns into, read in place as they were written.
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

    [TestMethod]
    public void German_BreaksAsItsReformedSpellingDoes()
    {
        var german = Hyphenator.For("de", "DE") ?? throw new AssertFailedException("no German patterns");

        Assert.AreEqual("Sil-ben-tren-nung", german.Hyphenated("Silbentrennung"));
        Assert.AreEqual("Do-nau-dampf-schiff-fahrt", german.Hyphenated("Donaudampfschifffahrt"));
        Assert.AreEqual("Über-grö-ßen-trä-ger", german.Hyphenated("Übergrößenträger"), "umlauts and sharp s are letters of the patterns");
        Assert.AreSame(german, Hyphenator.For("de-AT"), "every German is hyphenated alike, by the reformed spelling's patterns");
        Assert.AreSame(german, Hyphenator.For("de", "CH"));
    }

    [TestMethod]
    public void ACarriedLanguage_IsReadInPlace_FromTheImageTheBuildEmbedded()
    {
        foreach (var name in new[] { "en", "en-GB", "fr", "de" })
        {
            var language = Hyphenator.For(name)!.Language;
            var patterns = HyphenationLanguages.Patterns(language);

            Assert.IsTrue(patterns.Mapped, $"{language.Patterns}: read where the assembly is mapped, not copied");
            Assert.IsTrue(patterns.Count > 1000, $"{language.Patterns}: {patterns.Count} patterns");
        }
    }

    [TestMethod]
    public void AnImage_ScoresAsThePatternsItWasCompiledFrom()
    {
        // Liang's own example, from his thesis and the TeXbook's appendix H, with one word hyphenated by hand.
        var patterns = HyphenationPatterns.Read("hy3ph he2n hena4 hen5at 1na n2at 1tio 2io o2n", "ta-ble");

        Assert.AreEqual(9, patterns.Count);
        Assert.IsFalse(patterns.Mapped, "made, so held in its own array");

        Span<byte> scores = stackalloc byte[14];
        scores.Clear();
        patterns.Score(".hyphenation.", scores);
        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 3, 0, 0, 2, 5, 4, 2, 0, 2, 0, 0 }, scores.ToArray(), "hy3phen5ation: breaks before p and a");

        Assert.IsTrue(patterns.HandHyphenated("table", out var places));
        CollectionAssert.AreEqual(new byte[] { 2 }, places.ToArray());
        Assert.IsFalse(patterns.HandHyphenated("tables", out _));
    }

    [TestMethod]
    public void AnImageNotOfThisLayout_IsRefused()
    {
        var image = HyphenationImage.Written("1na", null);

        Assert.ThrowsExactly<InvalidDataException>(() => HyphenationPatterns.Of(new byte[32]), "no signature");
        Assert.ThrowsExactly<InvalidDataException>(() => HyphenationPatterns.Of(image.AsSpan(0, image.Length - 4)), "cut short");

        image[4] = 2;
        Assert.ThrowsExactly<InvalidDataException>(() => HyphenationPatterns.Of(image), "another version");
    }
}
