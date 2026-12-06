using System.Diagnostics;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Pdf;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.Features.Pdf.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The PDF reader as the Avalonia shell draws it, on the shell's own application and themes, over a real document: the pages are
/// read and shown with a thumbnail for each, the toolbar zooms the surface it stands over, the panel gives the pages room in a pane
/// too narrow for both and takes it back, and every control a journey names carries its AutomationId.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("pdf-ui")]
public class PdfViewTests
{
    private static PdfViewModel Opened(string sample = "outline.pdf")
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call =>
        {
            call.Arg<Action>()();
            return Task.CompletedTask;
        });
        return new PdfViewModel(TestSampleData.Path("pdf", sample), shell, VirtualFileSystem.Instance, new PdfConfig());
    }

    private static Window Show(Control view, double width = 1300)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = width, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>Pumps the UI thread until <paramref name="done"/>, or fails after ten seconds.</summary>
    private static void Until(Window window, Func<bool> done, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail($"not within ten seconds: {what}");
            Settle(window);
            Thread.Sleep(20);
        }
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    [TestMethod]
    public void TheView_DrawsThePdfViewModel()
    {
        var marks = typeof(PdfView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType);
        CollectionAssert.Contains(marks.ToArray(), typeof(PdfViewModel));
    }

    [TestMethod]
    public void TheDocument_IsReadAndShown_AThumbnailForEveryPage_AndTheViewCarriesTheIdsItsJourneyNames() => HeadlessShell.Run(() =>
    {
        var vm = Opened();
        var view = new PdfView(vm);
        var window = Show(view);
        try
        {
            Until(window, () => vm.PageCount == 3, "the document's three pages read");
            Until(window, () => view.GetVisualDescendants().OfType<ListBoxItem>().Count(row => row.DataContext is PdfPageThumbnail) == 3,
                  "a thumbnail for every page");
            StringAssert.Contains(Named<TextBlock>(view, "Pdf_PageCount").Text, "3");

            var ids = view.GetSelfAndVisualDescendants().OfType<Control>()
                .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    "PdfView", "Pdf_Pages", "Pdf_Thumbnails", "Pdf_Tab_Pages", "Pdf_Tab_Properties", "Pdf_Tab_Contents", "Pdf_Splitter",
                    "Pdf_TogglePanel", "Pdf_PreviousPage", "Pdf_PageNumber", "Pdf_PageCount", "Pdf_NextPage", "Pdf_ZoomOut", "Pdf_Zoom",
                    "Pdf_ZoomIn", "Pdf_FitWidth", "Pdf_FitPage", "Pdf_Find", "Pdf_FindPrevious", "Pdf_FindNext", "Pdf_FindStatus",
                    "Pdf_Undo", "Pdf_Redo", "Pdf_SheetEdit", "Pdf_Save", "Pdf_SaveAs", "Pdf_ExtractImages", "Pdf_Print", "Pdf_OpenExternal",
                },
                ids.ToArray());
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    });

    [TestMethod]
    public void TheZoomButtons_ZoomTheSurface_AndTheToolbarSaysHowLarge() => HeadlessShell.Run(() =>
    {
        var vm = Opened();
        var view = new PdfView(vm);
        var window = Show(view);
        try
        {
            Until(window, () => vm.PageCount == 3, "the document read");
            var pages = Named<NexaTextSurface>(view, "Pdf_Pages");
            var before = pages.Magnification;

            Named<Button>(view, "Pdf_ZoomIn").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle(window);

            Assert.AreEqual(before * 1.25, pages.Magnification, 1e-9);
            StringAssert.Contains(Named<TextBlock>(view, "Pdf_Zoom").Text, "%");
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    });

    [TestMethod]
    public void ThePageBox_SaysThePageGoneTo_AndTheLastPage_OnceTheReaderScrollsToTheEnd() => HeadlessShell.Run(() =>
    {
        var vm = Opened();
        var view = new PdfView(vm);
        var window = Show(view);
        window.Height = 600;
        try
        {
            Until(window, () => vm.PageCount == 3, "the document read");
            Until(window, () => vm.GoToPage(3), "the pages laid, to go to");
            Settle(window);
            Assert.AreEqual(3, vm.CurrentPage, "the page gone to, though the last page cannot reach the top");

            Assert.IsTrue(vm.GoToPage(vm.CurrentPage - 1));
            Settle(window);
            Assert.AreEqual(2, vm.CurrentPage, "and back a page from there");

            // The reader scrolls to the top, then to the end, themselves: the box follows the pages, and says the last at the end.
            var pages = Named<NexaTextSurface>(view, "Pdf_Pages");
            var middle = pages.TranslatePoint(new Point(pages.Bounds.Width / 2, pages.Bounds.Height / 2), window)!.Value;
            for (var notch = 0; notch < 30; notch++) window.MouseWheel(middle, new Vector(0, 1));
            Settle(window);
            Assert.AreEqual(1, vm.CurrentPage, "at the top, the first page");

            for (var notch = 0; notch < 30; notch++) window.MouseWheel(middle, new Vector(0, -1));
            Settle(window);
            Assert.AreEqual(3, vm.CurrentPage, "at the end, the last page");
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    });

    [TestMethod]
    public void ThePanel_GivesThePagesRoomInANarrowPane_AndTakesItBackOnceThereIsRoom() => HeadlessShell.Run(() =>
    {
        var vm = Opened();
        var window = Show(new PdfView(vm));
        try
        {
            Assert.IsTrue(vm.IsPanelOpen);

            window.Width = 450;
            Settle(window);
            Assert.IsFalse(vm.IsPanelOpen, "too narrow for the panel and the pages: the pages have it");

            window.Width = 1300;
            Settle(window);
            Assert.IsTrue(vm.IsPanelOpen, "room again: the panel is back");

            // Closed by the reader, it stays closed whatever the room.
            vm.TogglePanelCommand.Execute(null);
            window.Width = 1400;
            Settle(window);
            Assert.IsFalse(vm.IsPanelOpen);
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    });
}
