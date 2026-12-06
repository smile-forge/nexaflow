using Avalonia.Platform;
using Nexaflow.Features.Web.Views;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// Why a Web tab has no browser, as the fallback panel tells it. Getting this wrong is silent: the panel still appears, just
/// without the one link that fixes the machine — or with an install link for a failure that installing cannot fix.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-fallback")]
public class BrowserAvailabilityTests
{
    private static DetailedWebViewAdapterInfo Runtime(bool installed = true, bool supported = true, string reason = "")
        => new(WebViewAdapterType.WebView2, WebViewEngine.Blink, installed ? "140.0" : "", supported, installed, reason,
               WebViewEmbeddingScenario.NativeControlHost);

    [TestMethod]
    public void BeforeABrowserIsMade_AMissingRuntime_IsTheOneThatOffersItsInstall()
    {
        Assert.IsNull(BrowserAvailability.BeforeStart(Runtime()), "installed: the browser is made");

        var missing = BrowserAvailability.BeforeStart(Runtime(installed: false));
        Assert.IsNotNull(missing);
        Assert.IsTrue(missing.RuntimeMissing);
        Assert.AreEqual(Str.Get("Web.Browser.RuntimeMissing"), missing.Message);
    }

    [TestMethod]
    public void ABrowserThatWouldNotStart_ForAnotherReason_IsNotSentToInstallIt()
    {
        // A read-only profile folder, a blocked process: real failures that are not "go and install it".
        var failed = BrowserAvailability.Reported(Runtime(reason: "Access is denied."));

        Assert.IsNotNull(failed);
        Assert.IsFalse(failed.RuntimeMissing);
        Assert.AreEqual(Str.Get("Web.Browser.CouldNotStart"), failed.Message);
    }

    [TestMethod]
    public void ABrowserThatReportsNoTrouble_IsLeftRunning()
    {
        Assert.IsNull(BrowserAvailability.Reported(Runtime()));
        Assert.IsNull(BrowserAvailability.Reported(null));
        Assert.IsTrue(BrowserAvailability.Reported(Runtime(installed: false))!.RuntimeMissing);
    }
}
