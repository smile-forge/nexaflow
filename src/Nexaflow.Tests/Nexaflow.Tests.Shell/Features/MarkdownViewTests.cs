using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Threading;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Markdown;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Features.Writing.Views;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Markdown tab as the Avalonia shell draws it, on the shell's own application and themes: every control a journey names is there and
/// carries its AutomationId; the view-mode slider gives the pane to the rendered document, both halves or the raw source, the hidden half's
/// column closing with it; the outline opens beside the rendered document, lists its headings and marks the section being read; the footer
/// counts what is written; Translate asks for the language in a popup; and a closed page lets go of its view-model.
/// </summary>
[TestClass]
[DoNotParallelize]
public class MarkdownViewTests
{
    private string _tempDir = "";

    /// <summary>What the page waits a pause before doing — counting again once changes settle — run when the test lets the pauses run out.</summary>
    private readonly List<Action> _paused = [];

    [TestInitialize]
    public void Setup() => _tempDir = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-markdownview-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private const string Pets = "# Pets\n\nAll about them.\n\n## Cats\n\nThey purr.\n\n## Dogs\n\nThey bark.\n";

    private async Task<WritingViewModel> PageAsync(string text = Pets)
    {
        var path = Path.Combine(_tempDir, "pets.md");
        File.WriteAllText(path, text);
        var shell = Substitute.For<IShellServices>();
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Do<Action>(_paused.Add), Arg.Any<UiTimerPriority>()).Returns(_ => Substitute.For<IUiTimer>());
        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance);
        await vm.Loaded;
        return vm;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Every pause the page waits out run out, as time passing runs them, and the window settled after.</summary>
    private void PausesRunOut(Window window)
    {
        foreach (var elapsed in _paused) elapsed();
        Settle(window);
    }

    /// <summary>Waits, the dispatcher running, until <paramref name="done"/> holds — what the surfaces lay out comes in its own time.</summary>
    private static async Task<bool> Until(Window window, Func<bool> done)
    {
        for (var tries = 0; tries < 100; tries++)
        {
            Settle(window);
            if (done()) return true;
            await Task.Delay(20);
        }
        return done();
    }

    /// <summary>The whole document written over with <paramref name="text"/>, as a step the reader could take back.</summary>
    private static void WriteWhole(WritingViewModel vm, string text) => vm.Document.Write(ContentChange.Write(0, vm.Document.Current.Length, text));

    private static T Find<T>(Control root, string automationId) where T : Control
        => root.GetLogicalDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    [TestMethod]
    [CoversNode("writing-toolbar")]
    public void TheToolbar_CarriesEveryIdAJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            Assert.AreEqual("WritingView", AutomationProperties.GetAutomationId(view));
            foreach (var id in new[] { "Writing_ToggleOutline", "Writing_Summarize", "Writing_Translate", "Writing_Save", "Writing_SaveAs", "Writing_Print" })
                Assert.IsTrue(Find<Button>(view, id).IsEffectivelyVisible, id);
            Assert.IsTrue(Find<Slider>(view, "Writing_ViewMode").IsEffectivelyVisible);

            Assert.IsFalse(Find<Button>(view, "Writing_Save").IsEffectivelyEnabled, "nothing to save in a clean document");
            WriteWhole(vm,"# Pets\n\nChanged.\n");
            Settle(window);
            Assert.IsTrue(Find<Button>(view, "Writing_Save").IsEffectivelyEnabled, "an edit has something to save");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("markdown-view-mode")]
    public void TheSlider_GivesThePaneToOneHalfOrBoth_AndTheHiddenHalfsColumnCloses() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            var source = Find<NexaTextSurface>(view, "Writing_SourceBox");
            var rendered = Find<NexaTextSurface>(view, "Writing_Editor");
            var slider = Find<Slider>(view, "Writing_ViewMode");

            Assert.IsTrue(rendered.IsEffectivelyVisible, "the rendered document by default");
            Assert.IsFalse(source.IsEffectivelyVisible);

            slider.Value = 1;
            Settle(window);
            Assert.AreEqual(WritingViewMode.Split, vm.ViewMode, "the slider is the view mode");
            Assert.IsTrue(source.IsEffectivelyVisible && rendered.IsEffectivelyVisible, "the split shows both halves");
            Assert.IsTrue(source.Bounds.Width > 100 && rendered.Bounds.Width > 100, "and each has room");

            vm.ViewMode = WritingViewMode.Source;
            Settle(window);
            Assert.AreEqual(2, slider.Value, "the slider follows the view mode");
            Assert.IsFalse(rendered.IsEffectivelyVisible);
            Assert.IsTrue(source.Bounds.Width > 1000, "the raw source has the whole pane, not its share of it");

            vm.ViewMode = WritingViewMode.Rendered;
            Settle(window);
            Assert.IsFalse(source.IsEffectivelyVisible);
            Assert.IsTrue(rendered.Bounds.Width > 1000, "the rendered document has the whole pane back");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("writing-outline")]
    public void TheOutline_ListsTheRenderedHeadings_AndMarksTheSectionBeingRead() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            var outline = Find<ListBox>(view, "Writing_Outline");
            Assert.IsFalse(outline.IsEffectivelyVisible, "collapsed until asked for");

            vm.ToggleOutlineCommand.Execute(null);
            Assert.IsTrue(await Until(window, () => vm.Outline.Count == 3), "the rendered document's three headings are listed");
            CollectionAssert.AreEqual(new[] { "Pets", "Cats", "Dogs" }, vm.Outline.Select(item => item.Title).ToArray());
            Assert.IsTrue(outline.IsEffectivelyVisible);
            Assert.AreSame(vm.Outline[0], vm.OutlineAt, "the reader is at the top, in the first section");
            Assert.AreSame(vm.Outline[0], outline.SelectedItem, "and the outline marks it");

            vm.ToggleOutlineCommand.Execute(null);
            Settle(window);
            Assert.IsFalse(outline.IsEffectivelyVisible, "closed again");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("markdown-doc-stats")]
    public void TheFooter_CountsWhatIsWritten_AndSaysWhenItIsUnsaved() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync("one two three\nfour\n");
        using var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            var footer = view.GetLogicalDescendants().OfType<TextBlock>().Select(text => text.Text).ToList();
            CollectionAssert.Contains(footer, "4 words");
            CollectionAssert.Contains(footer, "2 lines");

            var unsaved = view.GetLogicalDescendants().OfType<TextBlock>().Single(text => text.Text == "Unsaved changes");
            Assert.IsFalse(unsaved.IsEffectivelyVisible, "a clean document is not unsaved");

            WriteWhole(vm,"five\n");
            Settle(window);
            Assert.IsTrue(unsaved.IsEffectivelyVisible);

            // The footer counts again once the changes settle, a pause after the last.
            PausesRunOut(window);
            CollectionAssert.Contains(view.GetLogicalDescendants().OfType<TextBlock>().Select(text => text.Text).ToList(), "1 words");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("markdown-translate")]
    public void Translate_AsksForTheLanguageInAPopup() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            var popup = view.GetLogicalDescendants().OfType<Popup>().Single(p => p.Name == "TranslatePopup");
            Assert.IsFalse(popup.IsOpen);

            vm.IsTranslateOpen = true;
            Settle(window);
            Assert.IsTrue(popup.IsOpen, "the language is asked for under the button");

            vm.CancelTranslateCommand.Execute(null);
            Settle(window);
            Assert.IsFalse(popup.IsOpen);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("writing-ui")]
    public void AClosedPage_LetsGoOfItsViewModel() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            Assert.IsNotNull(vm.FindInRendered);
            Assert.IsNotNull(vm.Printable);

            view.Dispose();
            Assert.IsNull(vm.FindInRendered, "the search no longer reaches into a surface that has gone");
            Assert.IsNull(vm.Printable);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [CoversNode("writing-toolbar")]
    public void InANarrowPane_TheToolbarsControlsStandApart_TheFileNameTrimmedAndTheButtonsDownToTheirIcons() => HeadlessShell.RunAsync(async () =>
    {
        var vm = await PageAsync();
        using var view = new WritingView(vm);
        var window = Show(view);
        try
        {
            foreach (var width in new[] { 1200.0, 640.0 })
            {
                window.Width = width;
                Settle(window);

                // Everything the toolbar holds, left to right, where it stands in the window.
                var name = view.FindControl<TextBlock>("FileNameLabel")!;
                var controls = new Control[]
                {
                    Find<Button>(view, "Writing_ToggleOutline"), name, Find<Slider>(view, "Writing_ViewMode"),
                    Find<Button>(view, "Writing_Summarize"), Find<Button>(view, "Writing_Translate"), Find<Button>(view, "Writing_Save"),
                    Find<Button>(view, "Writing_SaveAs"), Find<Button>(view, "Writing_Print"),
                };
                var bounds = controls.Select(control => control.TranslatePoint(default, window) is { } at ? new Rect(at, control.Bounds.Size) : default).ToArray();

                for (var left = 0; left < bounds.Length - 1; left++)
                    Assert.IsTrue(bounds[left].Right <= bounds[left + 1].Left + 0.5,
                                  $"at {width}: {AutomationProperties.GetAutomationId(controls[left])} {bounds[left]} runs into the next control, {bounds[left + 1]}");

                var label = Find<Button>(view, "Writing_Save").GetLogicalDescendants().OfType<TextBlock>().Single();
                Assert.AreEqual(width > 760, label.IsEffectivelyVisible, $"at {width} Save's word shows only while there is room for it");
            }
        }
        finally { window.Close(); }
    });
}
