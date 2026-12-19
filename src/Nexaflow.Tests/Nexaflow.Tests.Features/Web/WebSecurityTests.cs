using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// How safely a page came: the padlock reads what the browser reports — secure, not secure, a certificate gone past — with the
/// certificate's issuer and dates; a page stopped by a certificate that failed is replaced by the panel saying why, which goes back or,
/// asked, lets the browser past for that site; and a page that stopped working is replaced by the panel that reloads it.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-security")]
public class WebSecurityTests
{
    private string _folder = null!;

    [TestInitialize]
    public void Setup() => _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-websecurity-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    private async Task<(HtmlViewModel Page, NotingBrowser Browser)> PageAsync()
    {
        var path = Path.Combine(_folder, "page.html");
        File.WriteAllText(path, "<html></html>");
        var vm = new HtmlViewModel(path, VirtualFileSystem.Instance, Substitute.For<IShellServices>());
        await vm.Loaded;
        vm.WebViewAvailable = true;
        var browser = new NotingBrowser();
        vm.Live = browser;
        return (vm, browser);
    }

    [TestMethod]
    public void TheAddressAlone_SaysHowThePageCame_UntilTheBrowserSaysMore()
    {
        Assert.AreEqual(WebConnectionKind.Secure, WebConnection.ForAddress(new Uri("https://example.com/")).Kind);
        Assert.AreEqual(WebConnectionKind.NotSecure, WebConnection.ForAddress(new Uri("http://example.com/")).Kind);
        Assert.AreEqual(WebConnectionKind.Local, WebConnection.ForAddress(new Uri("file:///C:/page.html")).Kind);
        Assert.AreEqual(WebConnectionKind.Local, WebConnection.ForAddress(null).Kind, "the blank page before any");
    }

    [TestMethod]
    public void TheBrowsersSecurityState_GivesTheKind_TheCertificate_AndTheProtocol()
    {
        const string secure = """
            {"visibleSecurityState":{"securityState":"secure","certificateSecurityState":{
              "protocol":"TLS 1.3","subjectName":"example.com","issuer":"R11","validFrom":1767225600,"validTo":1798761600}}}
            """;
        var connection = WebConnection.FromSecurityState(secure, new Uri("https://example.com/"))!;

        Assert.AreEqual(WebConnectionKind.Secure, connection.Kind);
        Assert.AreEqual("example.com", connection.Certificate!.IssuedTo);
        Assert.AreEqual("R11", connection.Certificate.IssuedBy);
        Assert.AreEqual(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), connection.Certificate.ValidUntil);
        Assert.AreEqual("TLS 1.3", connection.Protocol);
        Assert.IsTrue(connection.IsSecure);
        Assert.IsFalse(connection.IsWarning);

        var goneP = WebConnection.FromSecurityState("""{"visibleSecurityState":{"securityState":"insecure-broken"}}""", new Uri("https://self-signed.example/"))!;
        Assert.AreEqual(WebConnectionKind.CertificateNotTrusted, goneP.Kind, "a certificate gone past is not trusted");
        Assert.IsTrue(goneP.IsWarning);

        var mixed = WebConnection.FromSecurityState("""{"visibleSecurityState":{"securityState":"neutral"}}""", new Uri("https://mixed.example/"))!;
        Assert.AreEqual(WebConnectionKind.NotSecure, mixed.Kind, "an HTTPS page that loaded part of itself over HTTP is not secure");

        Assert.AreEqual(WebConnectionKind.Local,
            WebConnection.FromSecurityState("""{"visibleSecurityState":{"securityState":"insecure"}}""", new Uri("file:///C:/page.html"))!.Kind,
            "a page on this PC crossed no network, whatever the browser makes of it");

        Assert.IsNull(WebConnection.FromSecurityState("{}", null), "no state, nothing said");
        Assert.IsNull(WebConnection.FromSecurityState("not json", null));
    }

    [TestMethod]
    public async Task ACertificateThatFailed_ReplacesThePage_AndGoingBack_LeavesTheSite()
    {
        var (vm, browser) = await PageAsync();
        vm.ReportNavigationStarting("https://bad.example/");
        vm.ReportHistory(canGoBack: true, canGoForward: false);

        vm.ReportCertificateProblem(new CertificateProblem(new Uri("https://bad.example/"), WebCertificateError.Expired, null));

        Assert.IsTrue(vm.HasCertificateProblem);
        Assert.IsFalse(vm.WebViewVisible, "the panel stands in for the page, and the browser's window would cover it");
        Assert.IsFalse(vm.IsLoading);

        vm.LeaveSiteCommand.Execute(null);

        Assert.IsFalse(vm.HasCertificateProblem);
        Assert.IsTrue(vm.WebViewVisible);
        CollectionAssert.AreEqual(new[] { "back" }, browser.Asked);
    }

    [TestMethod]
    public async Task ContinuingPastACertificate_LetsTheBrowserPastForThatSite()
    {
        var (vm, browser) = await PageAsync();
        vm.ReportNavigationStarting("https://router.local/");
        vm.ReportCertificateProblem(new CertificateProblem(new Uri("https://router.local/"), WebCertificateError.Invalid, null));

        vm.ContinueToSiteCommand.Execute(null);

        Assert.IsFalse(vm.HasCertificateProblem);
        CollectionAssert.AreEqual(new[] { "proceed router.local" }, browser.Asked);
    }

    [TestMethod]
    public async Task ANewPage_ClearsThePanels_AndThePadlockStartsFromItsAddress()
    {
        var (vm, _) = await PageAsync();
        vm.ReportCertificateProblem(new CertificateProblem(new Uri("https://bad.example/"), WebCertificateError.Revoked, null));
        vm.ReportCrash();

        vm.ReportNavigationStarting("http://plain.example/");

        Assert.IsFalse(vm.HasCertificateProblem);
        Assert.IsFalse(vm.IsCrashed);
        Assert.AreEqual(WebConnectionKind.NotSecure, vm.Connection.Kind);

        var reported = new WebConnection(WebConnectionKind.CertificateNotTrusted);
        vm.ReportConnection(reported);
        Assert.AreSame(reported, vm.Connection, "the browser's word replaces the address's");
    }

    [TestMethod]
    public async Task APageThatStoppedWorking_IsReplacedByThePanel_WhichReloadsIt()
    {
        var (vm, browser) = await PageAsync();

        vm.ReportCrash();
        Assert.IsTrue(vm.IsCrashed);
        Assert.IsFalse(vm.WebViewVisible);

        vm.ReloadCrashedCommand.Execute(null);
        Assert.IsFalse(vm.IsCrashed);
        Assert.IsTrue(vm.WebViewVisible);
        CollectionAssert.AreEqual(new[] { "reload" }, browser.Asked);
    }
}
