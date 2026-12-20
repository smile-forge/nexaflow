using System.IO;
using System.Linq;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Solver's settings, changed in Options, change the Solver opened after: set to start in LaTeX with the palette folded, it opens
/// on the LaTeX editor with the palette away; set to radians and two decimal places, sin(90) is answered as 0.89 — not 1, as degrees
/// would have it, nor to six places. A symbol pressed on the navigator joins the recent strip and is written to the Solver's saved
/// settings, so the strip outlives the app.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("solver")]
public class SolverSettingsJourneyTests : OptionsOverlayJourney
{
    [TestMethod]
    [JourneyCovers("node:solver-config")]
    [JourneyCovers("config:SolverConfig.StartMode")]
    [JourneyCovers("config:SolverConfig.ShowPalette")]
    [JourneyCovers("config:SolverConfig.Angles")]
    [JourneyCovers("config:SolverConfig.DecimalPlaces")]
    [JourneyCovers("config:SolverConfig.RecentSymbols")]
    public void Settings_changed_in_Options_govern_the_Solver_opened_after_and_a_symbol_used_is_kept()
    {
        // ── Options → Solver ─────────────────────────────────────────────────────
        var list = OpenOptions();
        SelectSection(list, "Solver", "cfg_StartMode");
        Check("Start in: Latex", () => Choose("cfg_StartMode", "Latex"));
        Check("Angles: Radians", () => Choose("cfg_Angles", "Radians"));
        Check("Decimal places: 2", () => Choose("cfg_DecimalPlaces", "2"));
        Check("Show palette: off", () => SetToggle("Options_Toggle", false));
        Check("Save keeps them and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();

        // ── The Solver opened after ──────────────────────────────────────────────
        Check("'/Solver' opens the Solver", () => AskTheAiBar("/Solver") && WaitForId("SolverView", 15) is not null);
        Check("It starts in the LaTeX editor, not the calculator", () =>
            WaitForId("Solver_LatexInput", 5) is not null && WaitForId("Solver_CalcInput", 1) is null);
        Check("with the palette folded away, its handle left to bring it back", () =>
            WaitForId("Solver_TogglePalette", 5)?.Patterns.Toggle.PatternOrDefault?.ToggleState.Value == ToggleState.Off
            && !Exists("Solver_Navigator"));

        // ── A symbol used is kept ────────────────────────────────────────────────
        Check("The handle opens the palette, the symbol navigator in it", () =>
            SetToggle("Solver_TogglePalette", true) && WaitForId("Solver_Navigator", 5) is not null);
        string? symbol = null;
        Check("A symbol pressed on the navigator joins the recent strip", () =>
            (symbol = PressFirstSymbol()) is not null && WaitForId($"Solver_Recent_{symbol}", 3) is not null);
        Check("and is written to the Solver's saved settings", () =>
            WaitForFs(() => SavedRecentSymbols() == 1, 5));

        // ── Radians, to two places ───────────────────────────────────────────────
        CheckDoes("Calc switches to the calculator", "Solver_Mode_Calc", () => WaitForId("Solver_CalcInput", 5) is not null);
        Check("sin(90) is typed", () =>
        {
            if (WaitForId("Solver_CalcInput", 5) is not { } calc) return false;
            calc.Click();
            Keyboard.Type("sin(90)");
            Wait.UntilInputIsProcessed();
            return WaitForId("SolverChip_equals_eval", 6) is not null;
        });
        CheckDoes("'=' answers it", "SolverChip_equals_eval", () => WaitForId("Solver_ResultBody", 6) is not null);
        Check("in radians, to two places: 0.89", () =>
            WaitForFs(() => Answer() is var answer && answer.Contains("0.89") && !answer.Contains("0.894"), 5));

        AssertJourney();
    }

    /// <summary>Picks <paramref name="display"/> in a setting's list, and says whether it is what the list now shows.</summary>
    private bool Choose(string automationId, string display)
    {
        if (WaitForId(automationId, 5)?.AsComboBox() is not { } choice) return false;
        try
        {
            choice.Select(display);
            choice.Collapse();
        }
        catch { return false; }
        return WaitForFs(() => Shows(choice, display), 3);
    }

    /// <summary>Whether a closed list shows <paramref name="display"/> as its choice: the words it draws, as a reader sees them.</summary>
    private static bool Shows(AutomationElement choice, string display) =>
        choice.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name == display);

    /// <summary>
    /// Presses the first symbol the navigator reaches, opening the first group of each ring until a ring of symbols, and gives its
    /// label — or null where none is reached.
    /// </summary>
    private string? PressFirstSymbol()
    {
        var navigator = WaitForId("Solver_Navigator", 5);
        for (var depth = 0; navigator is not null && depth < 5; depth++)
        {
            var tiles = Enumerable.Range(0, 8)
                                  .Select(i => navigator.FindFirstChild(cf => cf.ByAutomationId($"Solver_Navigator_Tile{i}")))
                                  .OfType<AutomationElement>()
                                  .ToList();
            if (tiles.FirstOrDefault(tile => tile.Properties.ItemType.ValueOrDefault != "Group") is { } symbol)
            {
                var label = symbol.Name;
                symbol.AsButton().Invoke();
                Wait.UntilInputIsProcessed();
                return label;
            }

            if (tiles.FirstOrDefault() is not { } group) return null;
            var named = group.Name;
            group.AsButton().Invoke();
            if (!WaitForFs(() => navigator.FindFirstChild(cf => cf.ByAutomationId("Solver_Navigator_Centre"))?.Name == named, 3)) return null;
        }
        return null;
    }

    /// <summary>How many symbols the Solver's saved settings keep for the recent strip, or -1 where none are saved.</summary>
    private int SavedRecentSymbols()
    {
        var folder = Path.Combine(ConfigDir, "solver");
        if (!Directory.Exists(folder)) return -1;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var saved = JsonDocument.Parse(stream);
                if (saved.RootElement.TryGetProperty("RecentSymbols", out var recent) && recent.ValueKind == JsonValueKind.Array)
                    return recent.GetArrayLength();
            }
            catch (IOException) { }
            catch (JsonException) { }
        }
        return -1;
    }

    /// <summary>The answer's text, as a screen reader reads it.</summary>
    private string Answer()
    {
        try { return WaitForId("Solver_ResultBody", 1)?.Patterns.Text.Pattern.DocumentRange.GetText(-1) ?? string.Empty; }
        catch { return string.Empty; }
    }
}
