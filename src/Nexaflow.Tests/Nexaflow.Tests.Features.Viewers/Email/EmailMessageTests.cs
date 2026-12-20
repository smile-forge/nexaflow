using System.IO;
using System.Linq;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Email.Model;
using Nexaflow.Features.Email.Reading;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Email;

/// <summary>
/// The message a page shows, decided once as it is read: which form the rendered body is drawn from and the words each form reads as,
/// which parts are attachments and which are pictures in the body, the text the assistant is handed, and an attachment found by a
/// search by its name, inside its text, or inside a message it carries.
/// </summary>
[TestClass]
public class EmailMessageTests
{
    private static Task<EmailMessage> ReadAsync(string sample) =>
        EmailMessage.ReadAsync(VirtualFileSystem.Instance, TestSampleData.Path("email", sample));

    private static TextSearchMatcher Matcher(string term)
    {
        Assert.IsTrue(TextSearchMatcher.TryCreate(new SearchRequest(term), out var matcher, out var error), error);
        return matcher!;
    }

    [TestMethod]
    [CoversNode("email-body")]
    public async Task AnHtmlMessage_IsRenderedFromItsHtml_AndReadAsItsPlainText()
    {
        using var message = await ReadAsync("simple.eml");

        Assert.IsTrue(message.HasHtmlBody);
        Assert.AreEqual(ContentLanguages.MarkdownLanguage, message.RenderedLanguage, "HTML is drawn as the markdown made of it");
        StringAssert.Contains(message.RenderedText, "quarterly report");
        Assert.IsFalse(message.RenderedText.Contains("<p>"), "and not as its markup");
        Assert.AreEqual(message.RenderedText, message.RenderedWords);
        Assert.AreEqual(message.PlainText, message.ReadableBody, "the assistant reads the words it was written in");
        Assert.AreEqual("Quarterly report", message.Title);
    }

    [TestMethod]
    [CoversNode("email-body")]
    public async Task ARichTextMessage_IsDrawnAsItsRtf_AndReadAsTheWordsItDraws()
    {
        const string Rtf = @"{\rtf1\ansi\pard Hello {\b Bob}.\par}";
        var path = Path.Combine(TestTemp.Root, $"nexaflow-{Guid.NewGuid():N}.msg");
        File.WriteAllBytes(path, new MsgBuilder().Binary(0x1009, MsgBuilder.Stored(Rtf)).Build());
        try
        {
            using var message = await EmailMessage.ReadAsync(VirtualFileSystem.Instance, path);

            Assert.AreEqual(RtfParser.Language, message.RenderedLanguage);
            Assert.AreEqual(Rtf, message.RenderedText);
            Assert.AreEqual("Hello Bob.", message.RenderedWords, "searched in what it says, not in how it is written");
            Assert.AreEqual(message.RenderedWords, message.PlainText, "with no text part of its own, its plain text is its words");
            Assert.IsNull(message.Pictures);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [CoversNode("email-attachment-strip")]
    public async Task APictureInTheBody_IsCountedNotListed_AndTheBodyIsGivenItsPictures()
    {
        using var message = await ReadAsync("inline-image.eml");

        Assert.AreEqual(1, message.InlineImageCount);
        Assert.AreEqual(0, message.Attachments.Count, "a picture inside the body is not an attachment to open");
        Assert.IsNotNull(message.Pictures);
        Assert.IsFalse(message.RenderedText.Contains("cid:", StringComparison.OrdinalIgnoreCase), "it is named by the file written out");
    }

    [TestMethod]
    [CoversNode("email-ai-act-read-email")]
    public async Task TheFullText_IsEveryHeaderThenTheWholeBody()
    {
        using var message = await ReadAsync("simple.eml");
        var text = message.FullText();

        StringAssert.StartsWith(text, "From: ");
        StringAssert.Contains(text, "Message-ID: <simple-001@example.com>");
        StringAssert.EndsWith(text.TrimEnd(), "Alice");
    }

    [TestMethod]
    [CoversNode("email-ai-act-list-attachments")]
    public async Task AnAttachment_IsFoundByEitherOfItsNames_AndListedWithItsTypeAndSize()
    {
        using var message = await ReadAsync("simple.eml");
        var notes = message.Attachments.Single();

        Assert.AreSame(notes, message.Attachment("NOTES.TXT"));
        Assert.AreSame(notes, message.Attachment(notes.EntryName));
        Assert.IsNull(message.Attachment("missing.pdf"));
        StringAssert.Contains(message.AttachmentListing(), "- notes.txt (text/plain");
    }

    [TestMethod]
    [CoversNode("email-find")]
    public async Task AnAttachment_IsMentionedByItsName_ItsText_AndAMessageItCarries()
    {
        using var simple = await ReadAsync("simple.eml");
        var notes = simple.Attachments.Single();
        Assert.IsTrue(notes.Mentions(Matcher("notes"), depth: 8), "by its name");
        Assert.IsTrue(notes.Mentions(Matcher("revenue"), depth: 8), "by the words inside it");
        Assert.IsFalse(notes.Mentions(Matcher("nowhere"), depth: 8));

        using var forwarded = await ReadAsync("forwarded.eml");
        var carried = forwarded.Attachments.Single(part => part.IsMessage);
        Assert.IsNotNull(carried.CarriedMessage());
        Assert.IsTrue(carried.Mentions(Matcher("Erin"), depth: 1), "inside the message it carries");
    }

    [TestMethod]
    [CoversNode("email-ai-act-read-attachment")]
    public void TextTypes_AreReadAsText_AndOthersAreNot()
    {
        foreach (var text in new[] { "text/plain; charset=utf-8", "application/json", "image/svg+xml", "message/rfc822" })
            Assert.IsTrue(EmailMimeTypes.IsText(text), text);
        foreach (var binary in new[] { "application/pdf", "image/png", "", null })
            Assert.IsFalse(EmailMimeTypes.IsText(binary), binary ?? "null");

        Assert.IsTrue(EmailMimeTypes.IsMessage("Message/RFC822"));
        Assert.IsFalse(EmailMimeTypes.IsMessage("text/plain"));
    }
}
