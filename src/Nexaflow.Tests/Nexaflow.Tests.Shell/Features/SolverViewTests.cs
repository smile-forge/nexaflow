using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Solver;
using Nexaflow.Features.Solver.Solving;
using Nexaflow.Features.Solver.Theming;
using Nexaflow.Features.Solver.ViewModels;
using Nexaflow.Features.Solver.Views;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Solver as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries
/// its AutomationId, the mode rail and the page pick the same tab and keep it through a move, a keypad key types where the caret is
/// without taking the keyboard, the symbol navigator's regions are buttons cut to their shapes, Ctrl+Enter answers with the first
/// chip and the answer is laid out across its cell, and the key tokens follow the theme's variant.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("solver-ui")]
public class SolverViewTests
{
    /// <summary>A shell whose UI work is handed to the dispatcher, as the real one hands it from the solvers' background thread.</summary>
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Action>()).GetTask());
        return shell;
    }

    private static (SolverViewModel Page, SolverView View, Window Window) Open(DefinitionMode mode = DefinitionMode.Calc)
    {
        var themes = new ThemeManager(Application.Current!);
        themes.Apply(ThemeOption.Dark);
        themes.ApplyContributions(new SolverThemeContribution().ResourceDictionaryUris);

        var page = new SolverViewModel(new SolverConfig { StartMode = mode.ToString(), ShowPalette = true }, Shell(), Substitute.For<IAIService>());
        var view = new SolverView(page);
        return (page, view, Show(view));
    }

    private static Window Show(Control view)
    {
        var window = new Window { Width = 1400, Height = 900, Content = view };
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

    /// <summary>Turns the dispatcher until <paramref name="done"/> holds, waiting out the chips' debounce between turns.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 100 && !done(); turn++)
        {
            await Task.Delay(30);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId && c.IsEffectivelyVisible);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static void Press(Button button) => button.Command!.Execute(button.CommandParameter);

    private static OctagonNavigator Navigator(Control view) => view.GetVisualDescendants().OfType<OctagonNavigator>().Single();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(SolverView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(SolverViewModel));

    [TestMethod]
    public void TheView_CarriesTheIdsItsJourneyNames_EachTabShowingItsOwn() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = Open();

        CollectionAssert.IsSubsetOf(new[]
        {
            "SolverView", "Solver_Mode_Calc", "Solver_Mode_Latex", "Solver_Mode_Text", "Solver_CalcInput", "Solver_TogglePalette",
            "Solver_Key_7", "Solver_Key_C",
        }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Solver_LatexInput"), "each tab shows its own editor and only that");
        Assert.IsFalse(Ids(view).Contains("Solver_Navigator"), "Calc has the keypad, not the navigator");

        page.Mode = DefinitionMode.Latex;
        Settle(window);
        CollectionAssert.IsSubsetOf(new[]
        {
            "Solver_LatexInput", "Solver_SourceToggle", "Solver_Navigator", "Solver_Navigator_Centre", "Solver_Navigator_Tile0", "Solver_Crumb_0",
        }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Solver_CalcInput"));
        Assert.IsFalse(Ids(view).Contains("Solver_Key_7"));
        Assert.IsFalse(Ids(view).Contains("Solver_ClearDefinition"), "nothing written, so nothing to clear");

        page.Mode = DefinitionMode.Text;
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Solver_TextInput"));
        Assert.IsFalse(Ids(view).Contains("Solver_LatexInput"));

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("solver-mode-rail")]
    public void TheRailAndThePage_PickTheSameTab_AndAMoveToAnotherWindowKeepsIt() => HeadlessShell.Run(() =>
    {
        var (page, view, first) = Open();
        var rail = view.GetVisualDescendants().OfType<VerticalTabControl>().Single();

        rail.SelectedValue = "Latex";
        Settle(first);
        Assert.AreEqual(DefinitionMode.Latex, page.Mode, "picking a tab on the rail picks the editor");

        page.Mode = DefinitionMode.Text;
        Settle(first);
        Assert.AreEqual("Text", rail.SelectedValue, "and the page picking one moves the rail");

        // Moved, as a tab dragged to another pane or window is: the rail is detached and attached again, and must not fall back to
        // its first tab and take the page with it.
        first.Content = null;
        Settle(first);
        var second = Show(view);
        Assert.AreEqual(DefinitionMode.Text, page.Mode);
        Assert.AreEqual("Text", rail.SelectedValue);

        view.Dispose();
        first.Close();
        second.Close();
    });

    [TestMethod]
    [CoversNode("solver-key-insert")]
    [CoversNode("solver-calc-keypad")]
    public void AKeypadKey_TypesWhereTheCaretIs_AndNeverTakesTheKeyboard() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = Open();
        var field = Named<TextBox>(view, "Solver_CalcInput");
        page.CalcText = "1+";
        Settle(window);
        field.Focus();
        field.CaretIndex = 2;

        var sin = Named<Button>(view, "Solver_Key_sin");
        Assert.IsFalse(sin.Focusable, "a key that took the keyboard would take the caret's place with it");

        Press(sin);
        Settle(window);

        var key = page.PaletteKeys.First(k => k.Label == "sin");
        Assert.AreEqual("1+" + key.Insert + "x" + key.Close, page.CalcText);
        Assert.AreEqual("x", field.SelectedText, "with nothing selected the function's argument is left selected to type over");
        Assert.IsTrue(field.IsFocused);

        Press(Named<Button>(view, "Solver_Key_C"));
        Settle(window);
        Assert.AreEqual(string.Empty, page.CalcText);

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("solver-symbol-sunburst")]
    [CoversNode("solver-breadcrumb")]
    public void TheNavigatorsRegions_AreButtonsCutToTheirShapes_OpeningRingsAndSteppingBack() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = Open(DefinitionMode.Latex);
        var navigator = Navigator(view);
        var centre = navigator.CentreRegion;
        var tile = navigator.TileRegion(0);

        Assert.AreEqual(page.LatexCentreLabel, AutomationProperties.GetName(centre));
        Assert.IsFalse(centre.IsEffectivelyEnabled, "the top ring has nowhere further up");
        Assert.AreEqual(page.LatexTiles[0].Label, AutomationProperties.GetName(tile));
        Assert.AreEqual("Group", AutomationProperties.GetItemType(tile), "a category opens a ring");
        Assert.AreEqual("Solver_Navigator_Tile0", AutomationProperties.GetAutomationId(tile));

        var category = page.LatexTiles[0].Label;
        Press(tile);
        Settle(window);
        Assert.AreEqual(category, page.LatexCentreLabel, "the category opened");
        Assert.IsTrue(centre.IsEffectivelyEnabled);
        Assert.AreEqual(0, centre.GetVisualChildren().Count(), "a region draws itself: a template's box would cover the rectangle it stands in");

        // The mitre: inside the top-right tile's box, but under the octagon's cut - the centre's, not the tile's.
        var corner = navigator.TileRegion(1);
        Assert.IsTrue(corner.IsVisible, "the category has a second group");

        // A press is found in what was last rendered, so render what the ring now is.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Settle(window);
        var underTheCut = navigator.TranslatePoint(new Point(corner.Bounds.Left + 2, corner.Bounds.Bottom - 2), window)!.Value;
        var aboveTheCut = navigator.TranslatePoint(new Point(corner.Bounds.Right - 4, corner.Bounds.Top + 4), window)!.Value;
        Assert.AreSame(centre, window.InputHitTest(underTheCut), "a press in the mitre goes to the region drawn there");
        Assert.AreSame(corner, window.InputHitTest(aboveTheCut));
        Assert.AreEqual("Solver_Crumb_1", AutomationProperties.GetAutomationId(Named<Button>(view, "Solver_Crumb_1")));

        Press(Named<Button>(view, "Solver_Crumb_0"));
        Settle(window);
        Assert.IsFalse(page.CanGoUpLatex, "the trail's first step goes straight back to the top");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("solver-recent-keys")]
    public void ASymbolPressedOnTheNavigator_TypesIntoTheFormula_AndJoinsTheRecentStrip() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = Open(DefinitionMode.Latex);
        var navigator = Navigator(view);

        while (page.LatexTiles.First(t => !t.IsGap).Opens)
        {
            Press(navigator.TileRegion(page.LatexTiles.ToList().FindIndex(t => !t.IsGap)));
            Settle(window);
        }

        var symbol = page.LatexTiles.First(t => !t.IsGap);
        var region = navigator.TileRegion(page.LatexTiles.ToList().IndexOf(symbol));
        Assert.AreEqual("Symbol", AutomationProperties.GetItemType(region));

        Press(region);
        Settle(window);

        Assert.IsTrue(page.HasText, "the symbol is written into the formula");
        Assert.IsTrue(Ids(view).Contains($"Solver_Recent_{symbol.Label}"), "and is offered again beside the navigator");
        Assert.IsTrue(Ids(view).Contains("Solver_ClearDefinition"));

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("solver-chip-run")]
    [CoversNode("solver-result-cell")]
    public void CtrlEnter_AnswersWithTheFirstChip_LaidAcrossItsCell() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = Open();
        var field = Named<TextBox>(view, "Solver_CalcInput");
        field.Focus();
        page.CalcText = "2+2*3";
        await Until(window, () => page.Chips.Count > 0, "a sum offers its chips");
        Assert.IsTrue(Ids(view).Contains("SolverChip_equals_eval"));

        window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
        await Until(window, () => page.Results.Count == 1 && !page.Results[0].IsBusy, "Ctrl+Enter takes up the first chip");

        Assert.AreEqual("2+2*3", page.CalcText, "and is not taken as a new line in the field");
        Assert.AreEqual(page.Chips[0].Label, page.Results[0].ChipLabel);

        var body = Named<NexaTextSurface>(view, "Solver_ResultBody");
        var list = Named<ItemsControl>(view, "Solver_Results");
        Assert.IsTrue(body.Bounds.Width > list.Bounds.Width / 2, "the answer is laid out across its cell, not squeezed into a column");
        Assert.IsTrue(body.Bounds.Height > 0);

        Press(Named<Button>(view, "Solver_Result_Remove"));
        Settle(window);
        Assert.AreEqual(0, page.Results.Count);
        Assert.IsFalse(Ids(view).Contains("Solver_Results"));

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("solver-palette-toggle")]
    public void TheChevron_FoldsThePaletteAway() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = Open();

        Named<ToggleButton>(view, "Solver_TogglePalette").IsChecked = false;
        Settle(window);

        Assert.IsFalse(page.IsPaletteOpen);
        Assert.IsFalse(Ids(view).Contains("Solver_Key_7"));
        Assert.IsTrue(Ids(view).Contains("Solver_TogglePalette"), "the handle stays, to bring it back");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("solver-calc-keypad")]
    public void TheThemeContribution_HoldsEveryKeyToken_InShadowOnALightTheme()
    {
        var uri = new SolverThemeContribution().ResourceDictionaryUris.Single();
        var tokens = (ResourceDictionary)AvaloniaXamlLoader.Load(uri);
        string[] keys =
        [
            "Solver.Key.Bg", "Solver.Key.HoverBg", "Solver.Key.PressedBg", "Solver.Key.Border",
            "Solver.Key.Digit", "Solver.Key.Operator", "Solver.Key.Function", "Solver.Key.Constant", "Solver.Key.Action",
            "Solver.Chip.Bg", "Solver.Chip.HoverBg", "Solver.Chip.Border",
        ];

        foreach (var key in keys)
        {
            Assert.IsTrue(tokens.TryGetResource(key, ThemeVariant.Dark, out _), $"{key} on a dark theme");
            Assert.IsTrue(tokens.TryGetResource(key, ThemeVariant.Light, out _), $"{key} on a light theme");
        }

        tokens.TryGetResource("Solver.Key.Bg", ThemeVariant.Dark, out var dark);
        tokens.TryGetResource("Solver.Key.Bg", ThemeVariant.Light, out var light);
        Assert.AreEqual(Colors.White.R, ((ISolidColorBrush)dark!).Color.R, "a light wash over a dark surface");
        Assert.AreEqual(Colors.Black.R, ((ISolidColorBrush)light!).Color.R, "a shadow over a light one");
    }
}
