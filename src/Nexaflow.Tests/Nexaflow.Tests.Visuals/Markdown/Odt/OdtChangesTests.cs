using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// The changes an OpenDocument tracks, shown as its settings say: what was deleted drawn struck through where it shows its changes, and not
/// drawn at all where its settings part says it shows only what the changes leave.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class OdtChangesTests
{
    private const string Content =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
        + "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" office:version=\"1.3\"><office:body><office:text>"
        + "<text:tracked-changes><text:changed-region text:id=\"ct1\"><text:deletion><office:change-info><dc:creator>Ann</dc:creator>"
        + "<dc:date>2024-01-02T03:04:05</dc:date></office:change-info><text:p>Removed</text:p></text:deletion></text:changed-region></text:tracked-changes>"
        + "<text:p>Kept <text:change text:change-id=\"ct1\"/>words.</text:p></office:text></office:body></office:document-content>";

    /// <summary>A settings part saying whether the document shows the changes it tracks.</summary>
    private static string Settings(bool shows) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-settings xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:config=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" office:version=\"1.3\"><office:settings>"
        + "<config:config-item-set config:name=\"ooo:configuration-settings\">"
        + $"<config:config-item config:name=\"ShowRedlineChanges\" config:type=\"boolean\">{(shows ? "true" : "false")}</config:config-item>"
        + "</config:config-item-set></office:settings></office:document-settings>";

    private static string Drawn(string source) =>
        string.Concat(Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light).Root.SelfAndDescendants()
                            .SelectMany(piece => piece.Marks.ToArray()).OfType<TextMark>().Select(mark => mark.Glyphs.Text));

    [TestMethod]
    public void WhatWasDeleted_IsDrawn_WhereTheDocumentShowsItsChanges()
    {
        StringAssert.Contains(Drawn(OdtTexts.Styles + "\n" + Content), "Removed", "shown, as a document whose settings say nothing is");
        StringAssert.Contains(Drawn(OdtTexts.Styles + "\n" + Content + Settings(shows: true)), "Removed");
    }

    [TestMethod]
    public void WhatWasDeleted_IsNotDrawn_WhereTheDocumentShowsWhatItsChangesLeave()
    {
        var drawn = Drawn(OdtTexts.Styles + "\n" + Content + Settings(shows: false));

        Assert.IsFalse(drawn.Contains("Removed", StringComparison.Ordinal), drawn);
        StringAssert.Contains(drawn, "Kept", "the text the changes leave, drawn as ever");
    }
}
