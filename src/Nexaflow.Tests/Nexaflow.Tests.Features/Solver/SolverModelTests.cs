using System;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Solver;
using Nexaflow.Features.Solver.Model;
using Nexaflow.Features.Solver.Palette;
using Nexaflow.Features.Solver.Solving;
using Nexaflow.Features.Solver.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Solver;

/// <summary>
/// The Solver's model, with no page and no window: what a keypad key does to the Calc field, what of an answer is carried forward,
/// where the symbol navigator stands, and how the recently-used strip keeps its places.
/// </summary>
[TestClass]
public class SolverModelTests
{
    private static PaletteKey CalcKey(string label) => CalcPalette.Pages.SelectMany(p => p.Keys).First(k => k.Label == label);

    // ── What a keypad key does to the Calc field ────────────────────────────

    [TestMethod]
    [CoversNode("solver-key-insert")]
    public void ADigitTypesAtTheCaretAndReplacesWhatIsSelected()
    {
        var seven = CalcKey("7");

        Assert.AreEqual(new CalcField("1 7+2", 3, 0), CalcKeyEdit.Apply(new CalcField("1 +2", 2, 0), seven));
        Assert.AreEqual(new CalcField("172", 2, 0), CalcKeyEdit.Apply(new CalcField("1+2", 1, 1), seven),
            "a selection is what a typed key replaces");
    }

    [TestMethod]
    [CoversNode("solver-key-insert")]
    public void AFunctionWrapsTheSelectionAndPutsTheCaretPastIt()
    {
        var sin = CalcKey("sin");

        var pressed = CalcKeyEdit.Apply(new CalcField("2*45", 2, 2), sin);

        Assert.AreEqual(new CalcField("2*" + sin.Insert + "45" + sin.Close, 2 + sin.Insert.Length + 2 + sin.Close.Length, 0), pressed);
    }

    [TestMethod]
    [CoversNode("solver-key-insert")]
    public void AFunctionOverNothingLeavesItsPlaceholderSelectedToTypeOver()
    {
        var sin = CalcKey("sin");

        var pressed = CalcKeyEdit.Apply(new CalcField("1+", 2, 0), sin)!.Value;

        Assert.AreEqual("1+" + sin.Insert + PaletteText.Placeholder + sin.Close, pressed.Text);
        Assert.AreEqual(PaletteText.Placeholder, pressed.Text.Substring(pressed.SelectionStart, pressed.SelectionLength),
            "the placeholder is selected, so the next keystroke replaces it");
    }

    [TestMethod]
    [CoversNode("solver-key-insert")]
    public void APostfixKeyNeedsSomethingBeforeIt()
    {
        var factorial = CalcPalette.Pages.SelectMany(p => p.Keys).First(k => k.InsertKind == KeyInsert.Postfix);

        Assert.IsNull(CalcKeyEdit.Apply(new CalcField("", 0, 0), factorial), "nothing to apply it to at the start");
        Assert.IsNull(CalcKeyEdit.Apply(new CalcField("3+", 2, 0), factorial), "nor straight after an operator");

        var pressed = CalcKeyEdit.Apply(new CalcField("3+4", 3, 0), factorial)!.Value;
        Assert.AreEqual("3+4" + factorial.Insert, pressed.Text);
        Assert.AreEqual(pressed.Text.Length, pressed.SelectionStart, "the caret follows what it added");
    }

    [TestMethod]
    [CoversNode("solver-key-insert")]
    public void AFieldThatSaysMoreThanItHoldsIsReadAsFarAsItGoes()
    {
        // A selection reported past the end - the field changed under a stale caret - lands at the end rather than throwing.
        var pressed = CalcKeyEdit.Apply(new CalcField("12", 9, 4), CalcKey("7"));

        Assert.AreEqual(new CalcField("127", 3, 0), pressed);
    }

    // ── What of an answer is carried forward ────────────────────────────────

    [TestMethod]
    [CoversNode("solver-result-reuse")]
    public void AnAnswerGoesBackAsItsRightHandSideWithoutItsFence()
    {
        Assert.AreEqual(@"\frac{1}{2}", SolverAnswer.AsNextDefinition("$$\nx^2 - 1 = \\frac{1}{2}\n$$"));
        Assert.AreEqual("8", SolverAnswer.AsNextDefinition("2+2*3 = 8"));
        Assert.AreEqual("x+1", SolverAnswer.AsNextDefinition("$$x+1$$"), "an answer with no equation goes back whole");
        Assert.AreEqual("a =", SolverAnswer.AsNextDefinition("a ="), "an equals with nothing after it is not a right-hand side");
        Assert.AreEqual(string.Empty, SolverAnswer.AsNextDefinition("  $$ $$ "));
    }

    // ── The symbol navigator ────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("solver-symbol-sunburst")]
    public void TheNavigatorOpensGroupsAndNamesSymbolsByTheirSlot()
    {
        var navigation = new SymbolNavigation(LatexPalette.Categories, LatexPalette.Slots, () => "Top");

        Assert.AreEqual("Top", navigation.CentreLabel);
        Assert.IsFalse(navigation.CanGoUp);
        Assert.IsFalse(navigation.Open("no.such.group"));
        Assert.IsNull(navigation.SymbolAt("latex.greek"), "a group's id names no symbol");

        Assert.IsTrue(navigation.Open("latex.greek"));
        Assert.IsTrue(navigation.Open("latex.greek.lower1"));
        Assert.AreEqual(3, navigation.Crumbs.Count);
        Assert.IsTrue(navigation.Crumbs[^1].IsCurrent);

        var first = navigation.Tiles[0];
        Assert.IsFalse(first.Opens);
        Assert.AreEqual(LatexPalette.Find("latex.greek.lower1")!.Keys[0], navigation.SymbolAt(first.Id));
        Assert.IsNull(navigation.SymbolAt("latex.greek.lower1#99"), "a slot past the group's keys names nothing");

        Assert.IsFalse(navigation.GoTo(2), "the step it stands on leads nowhere");
        Assert.IsTrue(navigation.GoTo(0));
        Assert.IsFalse(navigation.CanGoUp);
        Assert.IsFalse(navigation.Up());
    }

    // ── The recently-used strip ─────────────────────────────────────────────

    [TestMethod]
    [CoversNode("solver-recent-keys")]
    public void TheStripSaysWhenWhatItHoldsChangedAndKeepsItsPlacesAcrossASnapshot()
    {
        var clock = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var strip = new RecentSymbolStrip(2, () => clock);
        var keys = LatexPalette.Find("latex.greek.lower1")!.Keys.Where(k => !k.IsBlank).Take(3).ToArray();

        Assert.IsTrue(strip.Use(keys[0]));
        Assert.IsTrue(strip.Use(keys[1]));
        Assert.IsFalse(strip.Use(keys[0]), "a re-use stamps the time and changes nothing a reader sees");
        Assert.IsTrue(strip.Use(keys[2]));
        CollectionAssert.AreEqual(new[] { keys[0], keys[2] }, strip.Keys.ToArray(), "the newcomer took the stalest one's place");

        var again = new RecentSymbolStrip(2);
        again.Restore(strip.Snapshot(), LatexPalette.LeafGroups().SelectMany(g => g.Keys));
        CollectionAssert.AreEqual(strip.Keys.ToArray(), again.Keys.ToArray());
    }

    // ── Ctrl+Enter ──────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("solver-chip-run")]
    public async Task TheFirstChipCanBeTakenUpWithoutPickingIt()
    {
        var vm = new SolverViewModel(new SolverConfig(), SolverTestDoubles.Shell(), SolverTestDoubles.Ai("**42**"));

        await vm.RunFirstChipCommand.ExecuteAsync(null);
        Assert.AreEqual(0, vm.Results.Count, "with nothing on offer there is nothing to take up");

        vm.Mode = DefinitionMode.Calc;
        vm.DefinitionText = "2+2*3";
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !Offered(vm)) await Task.Delay(20);
        Assert.IsTrue(Offered(vm), "a sum offers its chips");

        string first;
        lock (SolverTestDoubles.Ui) first = vm.Chips[0].Label;

        await vm.RunFirstChipCommand.ExecuteAsync(null);

        Assert.AreEqual(1, vm.Results.Count);
        Assert.AreEqual(first, vm.Results[0].ChipLabel);
        Assert.IsFalse(vm.Results[0].IsBusy);

        static bool Offered(SolverViewModel vm)
        {
            lock (SolverTestDoubles.Ui) return vm.Chips.Count > 0;
        }
    }
}
