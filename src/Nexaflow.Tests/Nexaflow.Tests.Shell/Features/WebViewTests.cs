using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Features.Web.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;
using Avalonia.Headless;
using Avalonia.Input;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Web tab as the Avalonia shell draws it, on the shell's own application and themes: every control a journey names is
/// there and carries its AutomationId, Back and Forward wait for history, a shell overlay hides the browser, and a browser that
/// cannot run is replaced by the panel saying why — with the install link only when the runtime is what is missing. Its context
/// preview reminds of the page by a picture of it and its address. The browser itself needs a real desktop, so the page here
/// is driven through its view-model; the journey drives the real one.
/// </summary>
[TestClass]
[DoNotParallelize]
public class WebViewTests
{
    private string _tempDir = "";

    [TestInitialize]
    public void Setup() => _tempDir = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-webview-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private async Task<HtmlViewModel> PageAsync()
    {
        var path = Path.Combine(_tempDir, "page.html");
        File.WriteAllText(path, "<html><body>hi</body></html>");
        var vm = new HtmlViewModel(path, VirtualFileSystem.Instance, Substitute.For<IShellServices>());
        await vm.Loaded;
        return vm;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1000, Height = 700, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Find<T>(Control root, string automationId) where T : Control
        => root.GetLogicalDescendants().Concat(root.GetVisualDescendants()).OfType<T>().Distinct()
               .Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    /// <summary>A browser standing in for the real one: it answers each picture with the next of <paramref name="pictures"/>.</summary>
    private sealed class PicturingBrowser(params byte[]?[] pictures) : ILiveWebPage
    {
        private int _next;
        public readonly List<double> Asked = [];

        public Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct)
        {
            Asked.Add(maxEdge);
            return Task.FromResult(pictures[Math.Min(_next++, pictures.Length - 1)]);
        }

        public void Navigate(Uri address) { }
        public void GoBack() { }
        public void GoForward() { }
        public void Reload() { }
        public Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct) => Task.FromResult<WebScrollInfo?>(null);
        public Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct) => Task.CompletedTask;

        public Task FindAsync(string term, bool matchCase) => Task.CompletedTask;
        public void FindNext() { }
        public void FindPrevious() { }
        public void StopFinding() { }
        public void SetZoom(double factor) { }
        public void Print() { }
        public void ProceedPast(Uri address) { }

        public void SetMuted(bool muted) { }
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        using (var context = bitmap.CreateDrawingContext())
            context.FillRectangle(Brushes.SteelBlue, new Rect(0, 0, width, height));
        using var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    [TestMethod]
    [CoversNode("web-toolbar")]
    public void TheToolbar_CarriesEveryIdAJourneyNames_AndItsHistoryButtonsWaitForHistory() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        var window = Show(view);
        try
        {
            Assert.AreEqual("Web_View", AutomationProperties.GetAutomationId(view));
            foreach (var id in new[] { "Web_Back", "Web_Forward", "Web_Reload", "Web_OpenExternal", "Web_Security", "Web_Pin", "Web_Find", "Web_Print" })
                Assert.IsTrue(Find<Button>(view, id).IsEffectivelyVisible, id);

            Assert.AreEqual(vm.CurrentUrl, Find<TextBox>(view, "Web_Address").Text, "the address shown is the page's");
            Assert.IsFalse(Find<Button>(view, "Web_Back").IsEffectivelyEnabled, "nowhere to go back to yet");
            Assert.IsFalse(Find<Button>(view, "Web_Forward").IsEffectivelyEnabled);
            Assert.IsFalse(Find<Button>(view, "Web_Downloads").IsEffectivelyVisible, "no downloads, no button for them");
            Assert.IsFalse(Find<Button>(view, "Web_Pin").IsEffectivelyEnabled, "a file is not pinned as a link");

            vm.ReportHistory(canGoBack: true, canGoForward: false);
            Settle(window);
            Assert.IsTrue(Find<Button>(view, "Web_Back").IsEffectivelyEnabled, "history to go back through");
            Assert.IsFalse(Find<Button>(view, "Web_Forward").IsEffectivelyEnabled);
        }
        finally { window.Close(); }
    });

    /// <summary>A browser standing in for the real one, noting where it is sent.</summary>
    private sealed class SteeredBrowser : ILiveWebPage
    {
        public readonly List<Uri> Went = [];

        public void Navigate(Uri address) => Went.Add(address);
        public void GoBack() { }
        public void GoForward() { }
        public void Reload() { }
        public Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct) => Task.FromResult<byte[]?>(null);
        public Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct) => Task.FromResult<WebScrollInfo?>(null);
        public Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct) => Task.CompletedTask;

        public Task FindAsync(string term, bool matchCase) => Task.CompletedTask;
        public void FindNext() { }
        public void FindPrevious() { }
        public void StopFinding() { }
        public void SetZoom(double factor) { }
        public void Print() { }
        public void ProceedPast(Uri address) { }

        public void SetMuted(bool muted) { }
    }

    [TestMethod]
    [CoversNode("web-address-bar")]
    public void TheAddressBar_TypedIn_OffersWhereEnterGoes_EnterTakesTheBrowserThere_AndCtrlLComesBack() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        var browser = new SteeredBrowser();
        vm.Live = browser;
        var window = Show(view);
        try
        {
            var box = Find<TextBox>(view, "Web_Address");
            box.Focus();
            Settle(window);
            Assert.IsTrue(vm.AddressBar.IsEditing, "the caret in the bar begins typing");
            Assert.AreEqual(box.Text, box.SelectedText, "with the address chosen, so what is typed replaces it");

            window.KeyTextInput("bbc.co.uk");
            Settle(window);
            Assert.IsTrue(vm.AddressBar.IsOffering, "where Enter goes is offered under the bar");
            var offered = Find<ListBox>(view, "Web_Suggestions");
            Assert.IsTrue(offered.IsEffectivelyVisible);
            Assert.AreEqual("https://bbc.co.uk/", ((WebSuggestion)offered.SelectedItem!).Address.AbsoluteUri);

            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Settle(window);
            Assert.AreEqual("https://bbc.co.uk/", browser.Went.Single().AbsoluteUri, "Enter took the browser there");
            Assert.IsFalse(vm.AddressBar.IsEditing);
            Assert.IsFalse(vm.AddressBar.IsOffering);

            vm.ReportNavigationStarting("https://www.bbc.co.uk/");
            Settle(window);
            Assert.AreEqual("https://www.bbc.co.uk/", box.Text, "the bar follows the page once it is not typed in");

            window.KeyPress(Key.L, RawInputModifiers.Control, PhysicalKey.L, "l");
            Settle(window);
            Assert.IsTrue(vm.AddressBar.IsEditing, "Ctrl+L puts the caret back in the bar");
            Assert.AreEqual(box.Text, box.SelectedText, "with the whole address chosen");

            window.KeyTextInput("half");
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            Assert.AreEqual("https://www.bbc.co.uk/", box.Text, "Escape puts the page's address back");
            Assert.AreEqual(1, browser.Went.Count, "and goes nowhere");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("web-keys")]
    public void AKeyPressedInThePage_ReachesTheWindowsKeysAndTheTabs_AndTypingStaysThePages() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        vm.Live = new SteeredBrowser();
        var window = Show(view);
        var newTabs = 0;
        window.KeyBindings.Add(new KeyBinding
        {
            Gesture = new KeyGesture(Key.T, KeyModifiers.Control),
            Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => newTabs++),
        });
        try
        {
            Assert.IsTrue(view.OfferPageKey(Key.T, KeyModifiers.Control), "the window's Ctrl+T, pressed in the page, is the window's");
            Assert.AreEqual(1, newTabs);

            Assert.IsTrue(view.OfferPageKey(Key.F, KeyModifiers.Control), "and the tab's Ctrl+F is the tab's");
            Settle(window);
            Assert.IsTrue(vm.FindBar.IsOpen);
            Assert.IsTrue(Find<TextBox>(view, "Web_FindText").IsFocused, "with the caret in the find bar");

            Assert.IsFalse(view.OfferPageKey(Key.A, KeyModifiers.None), "typing is the page's");
            Assert.IsFalse(view.OfferPageKey(Key.B, KeyModifiers.Control), "a key nothing here takes goes on to the page");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("web-security")]
    public void ACertificateThatFailed_AndAPageThatStopped_AreShownInPanelsInsteadOfThePage() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        var browser = new SteeredBrowser();
        vm.Live = browser;
        var window = Show(view);
        try
        {
            var page = view.GetLogicalDescendants().OfType<NativeWebView>().Single();
            vm.ReportNavigationStarting("https://expired.example/");
            vm.ReportCertificateProblem(new CertificateProblem(new Uri("https://expired.example/"), WebCertificateError.Expired, null));
            Settle(window);

            Assert.IsTrue(Find<TextBlock>(view, "Web_CertificateHeading").IsEffectivelyVisible);
            Assert.IsFalse(page.IsVisible, "the browser's window would cover the panel");
            Assert.IsTrue(Find<Button>(view, "Web_CertificateBack").IsEffectivelyVisible);

            Find<Button>(view, "Web_CertificateContinue").Command!.Execute(null);
            Settle(window);
            Assert.IsFalse(Find<TextBlock>(view, "Web_CertificateHeading").IsEffectivelyVisible);

            vm.ReportCrash();
            Settle(window);
            Assert.IsTrue(Find<TextBlock>(view, "Web_CrashedHeading").IsEffectivelyVisible);
            Find<Button>(view, "Web_CrashedReload").Command!.Execute(null);
            Settle(window);
            Assert.IsFalse(Find<TextBlock>(view, "Web_CrashedHeading").IsEffectivelyVisible);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("web-airspace")]
    public void AShellOverlay_HidesTheBrowser_AndItsGoingBringsItBack() => HeadlessShell.RunAsync(async () =>
    {
        // Not shown: shown here, the headless platform's browser would fail to start, and the panel would hide it anyway.
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        var browser = view.GetLogicalDescendants().OfType<NativeWebView>().Single();
        Assert.IsTrue(browser.IsVisible);

        ((IAirspaceContent)view).SetCoveredByOverlay(true);
        Assert.IsFalse(browser.IsVisible, "a native window draws over the overlay unless it steps aside");

        ((IAirspaceContent)view).SetCoveredByOverlay(false);
        Assert.IsTrue(browser.IsVisible);
    });

    [TestMethod]
    [CoversNode("web-fallback")]
    public void ABrowserThatCannotRun_IsReplacedByThePanelSayingWhy_WithTheInstallLinkOnlyForAMissingRuntime() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        var panel = Find<Border>(view, "Web_FallbackPanel");
        Assert.IsFalse(panel.IsVisible, "no panel while the browser runs");

        vm.ReportBrowserUnavailable(runtimeMissing: false, "The embedded browser couldn't be started on this PC.");
        Assert.IsTrue(panel.IsVisible);
        Assert.IsFalse(view.GetLogicalDescendants().OfType<NativeWebView>().Single().IsVisible, "the browser steps aside for it");
        Assert.IsTrue(Find<Button>(view, "Web_FallbackOpenExternal").IsVisible, "the way out is offered");
        Assert.IsTrue(panel.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == vm.FailureMessage), "and why is said");
        Assert.IsFalse(Find<Button>(view, "Web_FallbackInstallRuntime").IsVisible, "installing cannot fix a browser that is installed");

        vm.RuntimeMissing = true;
        Assert.IsTrue(Find<Button>(view, "Web_FallbackInstallRuntime").IsVisible, "the one failure the reader can fix");
    });

    [TestMethod]
    [CoversNode("web-fallback")]
    public void OnAPlatformWhereTheBrowserCannotStart_TheTabFallsBack_RatherThanStayingBlank() => HeadlessShell.RunAsync(async () =>
    {
        // The headless platform has no native windows to put a browser in: NativeWebView says so in its AdapterInfo, as it says
        // any failure to start, and that is what the tab answers.
        var vm = await PageAsync();
        using var view = new HtmlView(vm);
        var window = Show(view);
        try
        {
            Assert.IsFalse(vm.WebViewAvailable);
            Assert.IsFalse(vm.IsLoading, "not left saying it is loading");
            Assert.IsTrue(Find<Border>(view, "Web_FallbackPanel").IsEffectivelyVisible);
            Assert.IsTrue(vm.FailureMessage.Length > 0);
        }
        finally { window.Close(); }
    });
    [TestMethod]
    [CoversNode("web-viewer-ai-preview")]
    public void ALoadedPage_IsPictured_SmallerThanTheAiIsShown() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        var browser = new PicturingBrowser(Png(48, 30));
        vm.Live = browser;

        await vm.TakeSnapshotAsync(CancellationToken.None);
        var tool = vm.GetClientTools().Single(t => t.Name == "capture_web_page");
        await tool.InvokeAsync(new System.Text.Json.Nodes.JsonObject(), CancellationToken.None);

        Assert.AreEqual(48, vm.Snapshot?.PixelSize.Width);
        Assert.AreEqual(2, browser.Asked.Count);
        Assert.IsTrue(browser.Asked[0] < browser.Asked[1], "the snapshot is only to recognise the page; the AI's capture is to read it");
    });

    [TestMethod]
    [CoversNode("web-viewer-ai-preview")]
    public void ACaptureThatComesBackEmpty_OrIsOvertaken_LeavesTheLastSnapshot() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        vm.Live = new PicturingBrowser(Png(16, 10), null, Png(32, 20));

        await vm.TakeSnapshotAsync(CancellationToken.None);
        var first = vm.Snapshot;
        await vm.TakeSnapshotAsync(CancellationToken.None);
        Assert.AreSame(first, vm.Snapshot, "nothing came back");

        await vm.TakeSnapshotAsync(new CancellationToken(canceled: true));
        Assert.AreSame(first, vm.Snapshot, "the next navigation cancelled it");
    });

    [TestMethod]
    [CoversNode("web-viewer-ai-preview")]
    public void WithoutABrowser_NothingIsCaptured() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        var browser = new PicturingBrowser(Png(16, 10));
        vm.Live = browser;
        vm.WebViewAvailable = false;

        await vm.TakeSnapshotAsync(CancellationToken.None);

        Assert.AreEqual(0, browser.Asked.Count);
        Assert.IsNull(vm.Snapshot);
    });

    [TestMethod]
    [CoversNode("web-viewer-ai-preview")]
    public void ThePreview_RemindsOfThePage_ByItsAddress_AndIsFreshEachTime() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        vm.PageTitle = "Release notes";

        Assert.AreEqual(typeof(PagePreview<HtmlViewModel>), typeof(WebContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");

        var first  = new WebContextPreview((PagePreview<HtmlViewModel>)vm.CreateContextPreview());
        var second = new WebContextPreview((PagePreview<HtmlViewModel>)vm.CreateContextPreview());
        Assert.AreNotSame(first, second, "a fresh control per selection; the last one was discarded");
        Assert.AreSame(vm, first.DataContext, "the preview binds to the page's own snapshot");

        var window = Show(first);
        try
        {
            var shown = first.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            CollectionAssert.Contains(shown, vm.CurrentUrl);
            CollectionAssert.DoesNotContain(shown, "Release notes", "the panel's header gives the page's title");
            CollectionAssert.DoesNotContain(shown, "page.html");
        }
        finally { window.Close(); }
    });
}
