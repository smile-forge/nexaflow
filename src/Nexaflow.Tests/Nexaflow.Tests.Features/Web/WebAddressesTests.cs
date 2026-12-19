using System;
using System.IO;
using System.Threading.Tasks;
using Nexaflow.Features.Web;
using Nexaflow.Features.Web.Model;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// What a Web tab is opened on, worked out to an address, and an address typed alone in the AI bar told apart from words. The
/// typed rule is deliberately narrow: only <c>http://</c> or <c>https://</c> written out says "go there" beyond doubt, so
/// <c>www.example.com</c>, a bare domain, a file's name and a sentence with an address in it all stay the assistant's.
/// </summary>
[TestClass]
[TestCategory("Unit")]
public class WebAddressesTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup() => _tempDir = Directory.CreateDirectory(
        Path.Combine(TestTemp.Root, "nexaflow-webaddr-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [TestMethod]
    [CoversNode("web-address-from-ai-bar")]
    [DataRow("https://example.com", "https://example.com/")]
    [DataRow("http://example.com/docs?q=1#top", "http://example.com/docs?q=1#top")]
    [DataRow("  https://example.com/a  ", "https://example.com/a")]
    [DataRow("HTTPS://Example.com/Path", "https://example.com/Path")]
    [DataRow("http://localhost:5000/app", "http://localhost:5000/app")]
    public void AnAddressWithItsSchemeWrittenOut_IsOpened(string typed, string opened)
        => Assert.AreEqual(opened, WebAddresses.FromTyped(typed)?.AbsoluteUri);

    [TestMethod]
    [CoversNode("web-address-from-ai-bar")]
    [DataRow("www.google.com", "a www. host without its scheme reads as well as a word does")]
    [DataRow("google.com", "a bare domain")]
    [DataRow("readme.md", "a file's name")]
    [DataRow("what is https://example.com", "an address inside a sentence is a question about it")]
    [DataRow("https://example.com is down", "and so is one followed by words")]
    [DataRow("ftp://example.com", "another scheme")]
    [DataRow("file:///C:/secret.txt", "a file address")]
    [DataRow("javascript:alert(1)", "script")]
    [DataRow("https://", "a scheme and nothing more")]
    [DataRow("", "nothing")]
    public void AnythingElse_IsWords(string typed, string because)
        => Assert.IsNull(WebAddresses.FromTyped(typed), because);

    [TestMethod]
    [CoversNode("web-address-bar")]
    [DataRow("bbc.co.uk", "https://bbc.co.uk/")]
    [DataRow("example.com/news?id=1", "https://example.com/news?id=1")]
    [DataRow("www.example.com", "https://www.example.com/")]
    [DataRow("bücher.de", "https://bücher.de/")]
    [DataRow("localhost:5000/app", "http://localhost:5000/app")]
    [DataRow("192.168.1.10", "http://192.168.1.10/")]
    [DataRow("[::1]:8080", "http://[::1]:8080/")]
    [DataRow("http://example.com/a", "http://example.com/a")]
    [DataRow("file:///C:/pages/a.html", "file:///C:/pages/a.html")]
    [DataRow("about:blank", "about:blank")]
    public void TheAddressBar_GoesToAnAddress_ItsSchemePutInFrontWhereItWasLeftOff(string typed, string address)
    {
        var destination = WebAddresses.FromAddressBar(typed, new WebConfig());

        Assert.IsNotNull(destination, typed);
        Assert.IsFalse(destination.IsSearch, typed);
        Assert.AreEqual(address, destination.Address.AbsoluteUri);
    }

    [TestMethod]
    [CoversNode("web-address-bar")]
    [DataRow("weather tomorrow", "weather%20tomorrow", "words")]
    [DataRow("nexaflow", "nexaflow", "one word, with no dot")]
    [DataRow("? example.com", "example.com", "a question mark asks for a search, whatever follows")]
    [DataRow("someone@example.com", "someone%40example.com", "an email address")]
    [DataRow("1.5", "1.5", "a number")]
    [DataRow("ftp://example.com", "ftp%3A%2F%2Fexample.com", "a scheme a Web tab does not go to")]
    [DataRow("javascript:alert(1)", "javascript%3Aalert%281%29", "script")]
    public void TheAddressBar_SearchesForAnythingElse(string typed, string terms, string because)
    {
        var destination = WebAddresses.FromAddressBar(typed, new WebConfig());

        Assert.IsNotNull(destination, because);
        Assert.IsTrue(destination.IsSearch, because);
        Assert.AreEqual("https://www.google.com/search?q=" + terms, destination.Address.AbsoluteUri, because);
    }

    [TestMethod]
    [CoversNode("web-address-bar")]
    public void TheAddressBar_GoesNowhere_WithNothingTyped()
    {
        Assert.IsNull(WebAddresses.FromAddressBar("   ", new WebConfig()));
        Assert.IsNull(WebAddresses.FromAddressBar("?", new WebConfig()));
    }

    [TestMethod]
    [CoversNode("web-address-bar")]
    public void ASearchIsMadeWithTheWorkspacesSearchAddress_AndOneThatCannotSearch_FallsBackToGoogle()
    {
        var duck = new WebConfig { SearchAddress = "https://duckduckgo.com/?q=%s" };
        Assert.AreEqual("https://duckduckgo.com/?q=two%20words", WebAddresses.FromAddressBar("two words", duck)!.Address.AbsoluteUri);

        foreach (var broken in new[] { "not an address %s", "https://example.com/no-place-for-words", "javascript:%s" })
            Assert.AreEqual("https://www.google.com/search?q=word",
                            new WebConfig { SearchAddress = broken }.SearchAddressFor("word").AbsoluteUri, broken);
    }

    [TestMethod]
    [CoversNode("web-viewer")]
    public async Task AWebAddress_IsGoneToAsItIs_AndAShortcut_WhereItPoints()
    {
        Assert.AreEqual("https://example.com/x.url", (await WebAddresses.ResolveAsync("https://example.com/x.url", VirtualFileSystem.Instance)).AbsoluteUri,
            "a web address ending in .url is still a web address, not a shortcut to read");

        var shortcut = Path.Combine(_tempDir, "link.url");
        File.WriteAllText(shortcut, "[InternetShortcut]\r\nURL=https://example.com/path\r\n");
        Assert.AreEqual("https://example.com/path", (await WebAddresses.ResolveAsync(shortcut, VirtualFileSystem.Instance)).AbsoluteUri);

        var broken = Path.Combine(_tempDir, "broken.url");
        File.WriteAllText(broken, "[InternetShortcut]\r\nIconIndex=0\r\n");
        Assert.AreEqual(WebAddresses.Blank, await WebAddresses.ResolveAsync(broken, VirtualFileSystem.Instance), "a shortcut naming nothing");

        Assert.AreEqual(WebAddresses.Blank, await WebAddresses.ResolveAsync(Path.Combine(_tempDir, "gone.url"), VirtualFileSystem.Instance),
            "one that cannot be read points nowhere, rather than failing the tab");
    }

    [TestMethod]
    [CoversNode("web-viewer")]
    public async Task AnHtmlFile_IsOpenedByItsFileAddress()
    {
        var page = Path.Combine(_tempDir, "page.html");
        File.WriteAllText(page, "<html></html>");

        var address = await WebAddresses.ResolveAsync(page, VirtualFileSystem.Instance);

        Assert.IsTrue(address.IsFile);
        Assert.AreEqual(page, address.LocalPath, true);
    }

    [TestMethod]
    [CoversNode("web-toolbar")]
    public void OnlyWebAndFileAddresses_AreHandedToTheDefaultBrowser()
    {
        Assert.IsTrue(WebAddresses.CanHandOver(new Uri("https://example.com")));
        Assert.IsTrue(WebAddresses.CanHandOver(new Uri("http://example.com")));
        Assert.IsTrue(WebAddresses.CanHandOver(new Uri("file:///C:/page.html")));
        Assert.IsFalse(WebAddresses.CanHandOver(new Uri("javascript:alert(1)")), "never a scheme a shortcut may carry");
        Assert.IsFalse(WebAddresses.CanHandOver(new Uri("ms-settings:privacy")));
    }
}
