using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.Core.UI;

/// <summary>
/// End-to-end first-run setup test: launches a fresh Nexaflow against an isolated config dir
/// (NEXAFLOW_CONFIG_DIR), drives the whole setup wizard configuring every step, then reads the
/// config the wizard wrote to disk and asserts it matches what was entered.
/// Excluded from headless/CI: --filter "TestCategory!=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[DoNotParallelize]
public class SetupWizardTests
{
    private string          _configDir = null!;
    private string          _aiDir     = null!;
    private Application      _app       = null!;
    private UIA3Automation   _automation = null!;
    private IDisposable?     _gate;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [TestInitialize]
    public void Setup()
    {
        // Taken the way every journey takes the machine — consent, a DPI-aware host, the gate. Launching on
        // its own, this ran straight through a declined prompt.
        _gate = UITestBase.TakeMachine();

        _configDir  = Path.Combine(TestTemp.Root, "nexaflow-uitest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_configDir);

        _automation = new UIA3Automation();

        var psi = new ProcessStartInfo(BuiltOutput.App) { UseShellExecute = false };
        psi.EnvironmentVariables[AppLaunchRecipe.ConfigDirVariable] = _configDir;   // isolated, fresh => first-run wizard
        _aiDir = Path.Combine(_configDir, "ai");                                    // and an empty model store of its own
        Directory.CreateDirectory(_aiDir);
        psi.EnvironmentVariables["NEXAFLOW_AI_DIR"] = _aiDir;
        _app = Application.Launch(psi);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { _app?.Kill(); } catch { /* already exited */ }
        _automation?.Dispose();
        _gate?.Dispose();               // hand the machine to the next host, however this test ended
        _gate = null;

        // Surface any unhandled exception the wizard logged (the dated crash logs live in the isolated dir).
        var crash = AppLaunchRecipe.ReadCrashLogs(_configDir);

        try { if (Directory.Exists(_configDir)) Directory.Delete(_configDir, recursive: true); } catch { }

        if (!string.IsNullOrWhiteSpace(crash))
            Assert.Fail($"The app logged an unhandled exception during the setup wizard:{Environment.NewLine}{crash}");
    }

    [TestMethod]
    [CoversNode("opt-ai-persona")]
    [CoversNode("ws-harness-choice")]
    [CoversNode("opt-section-shell")]
    [CoversNode("opt-shell-text-size")]
    [JourneyCovers("node:opt-setup-wizard")]
    public void FirstRunWizard_ConfiguresEveryStep_AndPersistsToDisk()
    {
        const string chosenTheme   = "Ocean";               // not the default (Dark)
        const string chosenTextSize = "16";                 // not the default (13)
        const string apiKey        = "sk-test-ABC123";
        const string baseUrl       = "https://example.test/anthropic";
        const string chosenModel   = "claude-sonnet-4-6";   // a non-first entry in Claude's static list
        const string personaName   = "TestBot";
        const string personaPrompt = "You are a test assistant.";
        var          projectDir    = _configDir;            // an existing directory (passes folder validation)

        var wizard = WaitForWindow("Nexaflow Setup");

        // ── Step 1: What's New (welcome) — no input ──
        ClickNext(wizard);

        // ── Step 2: Shell settings (custom control) — pick a theme and a text size; leave the rest ──
        var themeCombo = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("ShellThemeCombo"))?.AsComboBox());
        themeCombo.Select(chosenTheme);
        var textSizeCombo = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("ShellTextSizeCombo"))?.AsComboBox());
        textSizeCombo.Select(chosenTextSize);
        var compactView = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("ShellCompactViewToggle"))?.AsToggleButton());
        compactView.Toggle();   // on by default; off, the file lists' rows are a tenth taller
        ClickNext(wizard);

        // ── Back returns to a step as it was left ──
        WaitUntil(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("ShellThemeCombo")) is null);
        WizardButton(wizard, "WizardBackButton").Invoke();
        var themeAgain = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("ShellThemeCombo"))?.AsComboBox());
        Assert.AreEqual(chosenTheme, themeAgain.SelectedItem?.Text, "Back lost what the step was given.");
        ClickNext(wizard);

        // ── Who runs the AI — asked only on a machine that can run Nexaflow's own model. This journey sets up a
        // provider, so it takes that choice; Nexaflow's own models are there beside it, chosen until then. ──
        if (ReachHarness(wizard) is { } bridged)
        {
            bridged.Click();
            ClickNext(wizard);
        }

        // ── Step 3: pick the provider ──
        var providerList = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardProviderList"))?.AsListBox());
        providerList.Select("Claude");
        ClickNext(wizard);

        // ── Step 4: provider config (Claude API key + base URL) ──
        SetText(wizard, "cfg_ApiKey", apiKey, propertyChanged: true);
        SetText(wizard, "cfg_BaseUrl", baseUrl, propertyChanged: true);
        ClickNext(wizard);

        // ── Step 5: pick a model (the list loads asynchronously) ──
        var modelList = WaitFor(() =>
        {
            var lb = wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardModelList"))?.AsListBox();
            return lb is { } box && box.Items.Length > 0 ? box : null;
        });
        modelList.Select(chosenModel);
        ClickNext(wizard);

        // ── Step 6: persona (custom control; fields are NameBox / PromptBox by x:Name) ──
        SetText(wizard, "NameBox",   personaName,   propertyChanged: true);
        SetText(wizard, "PromptBox", personaPrompt, propertyChanged: true);
        ClickNext(wizard);

        // ── Step 7: projects — enable, then set the directory. The step hosts the feature's own
        // ProjectsConfigEditorControl (Projects 2.0), so drive its own ids, not cfg_* auto-ids. The checkbox's id is
        // its AutomationId, which UI Automation reports in place of its x:Name. ──
        var enableToggle = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("ProjectsConfig_Enable"))?.AsCheckBox());
        if (enableToggle.ToggleState != ToggleState.On) enableToggle.Toggle();

        var dirBox = WaitFor(() =>
        {
            var tb = wizard.FindFirstDescendant(cf => cf.ByAutomationId("ProjectDirectoryBox"))?.AsTextBox();
            return tb is { IsEnabled: true } ? tb : null;   // enabled only once projects is on
        });
        dirBox.Focus();
        dirBox.Text = projectDir;              // PropertyChanged-bound → commits without a focus change
        ClickNext(wizard);                     // Finish

        // ── Wizard closes, app writes config + opens the main window ──
        WaitUntil(() => GetWindow("Nexaflow Setup") is null);
        Thread.Sleep(750);

        // ── Verify the GLOBAL shell config (written to {root}\shell, not per-workspace) ──
        var shell = ReadConfig(_configDir, "shell");
        Assert.AreEqual(chosenTheme, shell.GetProperty("Theme").GetString(), "Shell theme not persisted.");
        Assert.IsFalse(shell.GetProperty("PrestartAtLogin").GetBoolean(), "PrestartAtLogin should remain off.");
        Assert.AreEqual(16d, shell.GetProperty("TextFontSize").GetDouble(), "Shell text size not persisted.");
        Assert.IsFalse(shell.GetProperty("CompactView").GetBoolean(), "Compact view turned off not persisted.");

        // ── Verify what landed on disk under Contexts\Default ──
        var defaultDir = Path.Combine(_configDir, "Contexts", "Default");

        var claude = ReadConfig(defaultDir, "claude");
        // The ApiKey is [Secret]: on disk it must be DPAPI-encrypted ("enc:…"), never plaintext —
        // and must decrypt back to what the wizard collected (same user, so we can verify here).
        var storedKey = claude.GetProperty("ApiKey").GetString()!;
        StringAssert.StartsWith(storedKey, "enc:", "Claude ApiKey must be encrypted at rest.");
        Assert.IsFalse(storedKey.Contains(apiKey), "Claude ApiKey must not be plaintext on disk.");
        var decrypted = System.Text.Encoding.UTF8.GetString(
            System.Security.Cryptography.ProtectedData.Unprotect(
                Convert.FromBase64String(storedKey["enc:".Length..]), null,
                System.Security.Cryptography.DataProtectionScope.CurrentUser));
        Assert.AreEqual(apiKey, decrypted, "Claude ApiKey did not round-trip through DPAPI.");
        Assert.AreEqual(baseUrl, claude.GetProperty("BaseUrl").GetString(), "Claude BaseUrl not persisted.");

        var ai = ReadConfig(defaultDir, "ai-abilities");
        // A setup that takes a provider alone gives it every reasoning row and nothing else: Claude offers no other kind of
        // model, so no other row is filled. The Local column keeps a model chosen for each job this machine runs, ticked in no row.
        var columns = ai.GetProperty("Columns").EnumerateArray().ToList();
        static bool IsLocal(string? id) => id!.StartsWith("local-", StringComparison.Ordinal);
        var column = columns.Single(c => !IsLocal(c.GetProperty("Id").GetString()));
        Assert.AreEqual("Claude",     column.GetProperty("ProviderName").GetString(), "AI column provider wrong.");
        Assert.AreEqual(chosenModel,  column.GetProperty("Model").GetString(),        "AI column model wrong.");
        var columnId = column.GetProperty("Id").GetString();
        var assignments = ai.GetProperty("Assignments");
        Assert.IsTrue(assignments.EnumerateObject().Any(), "No ability assignments written.");
        string[] languageRoles = ["Disambiguation", "GeneralIntelligence", "ImageRecognition"];
        foreach (var role in languageRoles)
            CollectionAssert.AreEqual(new[] { columnId }, assignments.GetProperty(role).EnumerateArray().Select(id => id.GetString()).ToArray(),
                $"Ability '{role}' not assigned to the chosen model alone.");
        Assert.IsFalse(assignments.EnumerateObject().SelectMany(a => a.Value.EnumerateArray()).Any(id => IsLocal(id.GetString())),
                       "The Local column is ticked in no row.");

        var persona = ReadConfig(defaultDir, "ai-persona");
        Assert.AreEqual(personaName,   persona.GetProperty("Name").GetString(),         "Persona name not persisted.");
        Assert.AreEqual(personaPrompt, persona.GetProperty("SystemPrompt").GetString(), "Persona prompt not persisted.");

        var projects = ReadConfig(defaultDir, "projects");
        Assert.IsTrue(projects.GetProperty("EnableProjects").GetBoolean(), "EnableProjects not persisted.");
        Assert.AreEqual(projectDir, projects.GetProperty("ProjectDirectory").GetString(), "Project directory not persisted.");
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("ws-harness-choice")]
    [SecondLaunch(SecondLaunchReason.SecondState, "the wizard runs once, on a first run: another way through it needs another")]
    public void ChoosingOwnModels_OffersTheirDownload_AndLaterDownloadsNothing()
    {
        var wizard = WaitForWindow("Nexaflow Setup");
        ClickNext(wizard);   // What's New
        ClickNext(wizard);   // Shell settings
        if (ReachHarness(wizard) is null) Assert.Inconclusive("This machine has no GPU Nexaflow's own model fits, so the wizard does not offer it.");
        ClickNext(wizard);   // Nexaflow's own models, as chosen

        var later = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardDownloads_Later"))?.AsButton());
        Assert.IsFalse(WizardButton(wizard, "WizardNextButton").IsEnabled,
                       "the step waits on a choice: download now, or later");
        later.Invoke();
        WaitUntil(() => WizardButton(wizard, "WizardNextButton").IsEnabled);

        WizardButton(wizard, "WizardSkipButton").Invoke();
        WaitUntil(() => GetWindow("Nexaflow Setup") is null);
        Thread.Sleep(3000);
        Assert.AreEqual(0, Directory.EnumerateFiles(_aiDir, "*", SearchOption.AllDirectories).Count(), "Later downloads nothing");
    }

    [TestMethod]
    [CoversNode("ws-harness-choice")]
    [SecondLaunch(SecondLaunchReason.SecondState, "the wizard runs once, on a first run, and here it leaves downloads going")]
    public void DownloadNow_StartsTheModelsDownloading_InTheStep()
    {
        var wizard = WaitForWindow("Nexaflow Setup");
        ClickNext(wizard);   // What's New
        ClickNext(wizard);   // Shell settings
        if (ReachHarness(wizard) is null) Assert.Inconclusive("This machine has no GPU Nexaflow's own model fits, so the wizard does not offer it.");
        ClickNext(wizard);   // Nexaflow's own models, as chosen

        WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardDownloads_Later"))?.AsButton());
        var now = wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardDownloads_Now"))?.AsButton();
        if (now is not { IsOffscreen: false })
        {
            Assert.Inconclusive("This machine's drive has too little room for the models, so only Later is offered.");
            return;
        }
        now.Invoke();

        // The models download into the store's folder — the run's own — and the wizard can be finished meanwhile.
        WaitUntil(() => Directory.EnumerateFiles(_aiDir, "*", SearchOption.AllDirectories).Any());
        Assert.IsTrue(WizardButton(wizard, "WizardNextButton").IsEnabled,
                      "the wizard can be finished while the downloads go on");
    }

    /// <summary>Waits for the step after the shell's settings: who runs the AI where this machine can run Nexaflow's own model —
    /// returning its cloud choice once it has checked that Nexaflow's own models are chosen, and that there are only the two —
    /// or the provider list where it cannot, returning null.</summary>
    private RadioButton? ReachHarness(Window wizard)
    {
        WaitUntil(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardProviderList")) is not null
                     || wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardHarness_Bridged")) is not null);
        if (wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardHarness_Bridged"))?.AsRadioButton() is not { } bridged) return null;
        Assert.IsTrue(wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardHarness_Owned"))?.AsRadioButton().IsChecked == true,
                      "Nexaflow's own models are offered first, and chosen");
        Assert.AreEqual(2, wizard.FindAllDescendants(cf => cf.ByControlType(ControlType.RadioButton)).Length,
                        "two choices: Nexaflow's own models, or a cloud provider");
        return bridged;
    }

    /// <summary>Sets a text field by automation id. For LostFocus-bound fields pass propertyChanged:false
    /// and tab away afterwards; here all callers are PropertyChanged-bound or handle focus themselves.</summary>
    private void SetText(Window wizard, string automationId, string value, bool propertyChanged)
    {
        var box = WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.AsTextBox());
        box.Focus();
        box.Text = value;
        if (!propertyChanged) Keyboard.Type(VirtualKeyShort.TAB);
    }

    /// <summary>Clicks Next/Finish once it's enabled (its enabled-state tracks the step's validity).</summary>
    private void ClickNext(Window wizard)
    {
        var next = WaitFor(() =>
        {
            var btn = wizard.FindFirstDescendant(cf => cf.ByAutomationId("WizardNextButton"))?.AsButton();
            return btn is { IsEnabled: true } ? btn : null;
        });
        next.Invoke();
    }

    /// <summary>The wizard's button <paramref name="automationId"/>, waited for, so a missing one fails as a timeout rather than a null.</summary>
    private static Button WizardButton(Window wizard, string automationId) =>
        WaitFor(() => wizard.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.AsButton());

    private Window WaitForWindow(string title)
    {
        Window? found = null;
        WaitUntil(() => (found = GetWindow(title)) is not null);
        return found!;
    }

    private Window? GetWindow(string title)
    {
        try
        {
            return _app.GetAllTopLevelWindows(_automation)
                       .FirstOrDefault(w => string.Equals(w.Title, title, StringComparison.Ordinal));
        }
        catch { return null; }
    }

    private static T WaitFor<T>(Func<T?> probe) where T : class
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < Timeout)
        {
            T? result = null;
            try { result = probe(); } catch { /* element not ready yet */ }
            if (result is not null) return result;
            Thread.Sleep(100);
        }
        throw new TimeoutException($"Condition not met within {Timeout.TotalSeconds:0}s.");
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < Timeout)
        {
            try { if (condition()) return; } catch { /* retry */ }
            Thread.Sleep(100);
        }
        throw new TimeoutException($"Condition not met within {Timeout.TotalSeconds:0}s.");
    }

    /// <summary>Reads the single <c>config_*.json</c> under <c>{baseDir}\{configName}\</c> and returns its root.</summary>
    private static JsonElement ReadConfig(string baseDir, string configName)
    {
        var dir = Path.Combine(baseDir, configName);
        Assert.IsTrue(Directory.Exists(dir), $"Expected config directory '{dir}' was not created.");
        var file = Directory.GetFiles(dir, "config_*.json").SingleOrDefault();
        Assert.IsNotNull(file, $"No config_*.json written under '{dir}'.");
        using var doc = JsonDocument.Parse(File.ReadAllText(file!));
        return doc.RootElement.Clone();
    }
}
