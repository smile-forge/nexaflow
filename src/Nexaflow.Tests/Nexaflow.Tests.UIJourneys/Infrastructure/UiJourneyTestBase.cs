using System;
using System.Collections.Generic;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using System.Diagnostics;
using System.Linq;
using System.IO;
using FlaUI.Core.Capturing;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.Definitions;
using System.Threading;
using System.Windows;

namespace Nexaflow.Tests.UIJourneys.Infrastructure;

/// <summary>
/// Base for per-section UI "journey" tests: launch the app once (via <see cref="UITestBase"/>), open a
/// feature, then exercise every control of that section in a single pass — amortising the ~20s app launch.
/// <para>
/// Control checks are <b>soft</b>: each is recorded via <see cref="CheckPresent"/>/<see cref="CheckInvoke"/>/
/// <see cref="Check"/>, and <see cref="AssertJourney"/> fails once at the end listing every miss. So a single
/// un-tagged or broken control doesn't abort the rest of the section's coverage.
/// </para>
/// Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
public abstract partial class UiJourneyTestBase : FileSystemUiTestBase
{
    private readonly List<string> _failures = [];
    private int _checks;

    /// <summary>Each check as it ran: how long the journey spent before it (its own steps and sleeps) and in it.</summary>
    private readonly List<(string Label, TimeSpan Before, TimeSpan Took)> _laps = [];
    private Stopwatch? _sinceLastCheck;
    private int _checkDepth;

    /// <summary>How many of the slowest checks <see cref="AssertJourney"/> prints.</summary>
    private const int SlowestShown = 12;

    /// <summary>Runs a check and records its time. A check made inside another (Invoke checks presence first) is
    /// part of the outer one's time, not a lap of its own.</summary>
    private T Timed<T>(string label, Func<T> check)
    {
        if (_checkDepth++ > 0)
        {
            try { return check(); }
            finally { _checkDepth--; }
        }
        var before = _sinceLastCheck?.Elapsed ?? TimeSpan.Zero;
        var took = Stopwatch.StartNew();
        try { return check(); }
        finally
        {
            _checkDepth--;
            _laps.Add((label, before, took.Elapsed));
            _sinceLastCheck = Stopwatch.StartNew();
        }
    }

    /// <summary>
    /// Opens <paramref name="fileName"/> in a specific viewer by selecting it in the file browser and
    /// clicking its ActionStrip action (by <paramref name="actionDisplayName"/>) — deterministic, unlike a
    /// double-click which only fires the <i>default</i> file-type mapping. Returns the viewer root (or null).
    /// </summary>
    protected AutomationElement? OpenFileVia(string folder, string fileName, string actionAutomationId,
                                             string viewerAutomationId, int seconds = 15)
    {
        NavigateFileBrowserTo(folder);

        OpenStackHolding(fileName);
        var row = WaitForName(fileName, 3) ?? FileRowInView(fileName);
        Assert.IsNotNull(row, $"File '{fileName}' not found in the file list.");
        row!.Click();                       // select → ActionStrip lists this file's actions
        Wait.UntilInputIsProcessed();
        System.Threading.Thread.Sleep(200);

        var action = WaitForId(actionAutomationId, 6);
        Assert.IsNotNull(action, $"Action '{actionAutomationId}' not found in the ActionStrip for '{fileName}'.");
        action!.AsButton().Invoke();
        Wait.UntilInputIsProcessed();

        return WaitForId(viewerAutomationId, seconds);
    }

    /// <summary>
    /// The file list's row for <paramref name="fileName"/>, scrolled to a page at a time. A list that makes only the rows on screen
    /// (the Avalonia file browser's grid) has no element for a file below the fold, so a fixture folder longer than the window has
    /// to be paged through before the file can be found by its name.
    /// </summary>
    private AutomationElement? FileRowInView(string fileName)
    {
        var list = WaitForId("FileListView", 2);
        var scroll = list?.Patterns.Scroll.PatternOrDefault;
        if (list is null || scroll is null || !scroll.VerticallyScrollable.Value) return null;

        AutomationElement? Row() => list.FindFirstDescendant(cf => cf.ByName(fileName).And(cf.ByControlType(ControlType.DataItem)));

        for (var page = 0; page < 40; page++)
        {
            if (Row() is { } row) return row;
            if (scroll.VerticalScrollPercent.Value >= 99.0) break;
            scroll.Scroll(FlaUI.Core.Definitions.ScrollAmount.NoAmount, FlaUI.Core.Definitions.ScrollAmount.LargeIncrement);
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(120);
        }
        return Row();
    }

    // ── Soft checks ──────────────────────────────────────────────────────────

    /// <summary>
    /// How long a journey may spend <b>waiting</b> on controls before it stops paying for waits.
    /// <para>
    /// Per-check timeouts are additive, and a journey walking a broken page pays every one of them. The
    /// Search journey's fourteen 60-second waits stack into roughly a quarter of an hour of a machine
    /// sitting apparently idle before it says anything at all — so the soft-check report, which is the
    /// entire point of checking softly, arrives long after anyone has stopped watching and hit Ctrl+C.
    /// Past the budget each remaining check gets one look instead of a wait: still truthful about a
    /// control that is there, no longer paying a minute to confirm one that is not.
    /// </para>
    /// The longest healthy journey is comfortably under a minute, so this only bites once something is
    /// already wrong. Override it for a journey that genuinely waits on real work.
    /// </summary>
    protected virtual TimeSpan JourneyBudget => TimeSpan.FromSeconds(120);

    /// <summary>Started at the first check, so the app launch is not charged to the journey's budget.</summary>
    private Stopwatch? _clock;
    private bool _budgetReported;

    /// <summary>Captures what the journey saw at each failure; made at the first one.</summary>
    private JourneyEvidence? _evidence;

    /// <summary>
    /// <paramref name="wanted"/> seconds, or what is left of <see cref="JourneyBudget"/> — whichever is
    /// less, and never less than one. A single look still distinguishes a control that is present from
    /// one that is missing; a zero would report every remaining control missing without looking at all.
    /// <para>Wrap any wait a journey performs for itself, so its own loops are budgeted like the checks.</para>
    /// </summary>
    protected int Affordable(int wanted)
    {
        _clock ??= Stopwatch.StartNew();
        var left = (int)(JourneyBudget - _clock.Elapsed).TotalSeconds;
        if (left >= wanted) return wanted;

        if (left <= 0 && !_budgetReported)
        {
            _budgetReported = true;
            _failures.Add($"Journey budget of {JourneyBudget.TotalSeconds:0}s spent — every check below got " +
                          "one look rather than its full wait, so read them as consequences of the first miss.");
        }
        return Math.Max(1, left);
    }

    /// <summary>Records whether a control with <paramref name="automationId"/> is present + on-screen.</summary>
    protected AutomationElement? CheckPresent(string label, string automationId, int seconds = 5) => Timed(label, () =>
    {
        _checks++;
        var el = WaitForId(automationId, Affordable(seconds));
        if (el is null) NoteFailure(label, $"{label}: control '{automationId}' not found.", missedId: automationId);
        return el;
    });

    /// <summary>
    /// Records a failed check together with what the journey saw at that moment (<see cref="JourneyEvidence"/>): a capture
    /// of the window and its automation tree, and — for a control that was not found (<paramref name="missedId"/>) — whether
    /// it turned up later. The capture's time is not charged to <see cref="JourneyBudget"/>: it is the journey reporting,
    /// not waiting.
    /// </summary>
    private void NoteFailure(string label, string failure, string? missedId = null)
    {
        _clock?.Stop();
        try
        {
            _evidence ??= new JourneyEvidence(Automation, () => MainWindow, () => FailureFolder);
            _failures.Add(failure + _evidence.Capture(label, failure, missedId));
        }
        finally { _clock?.Start(); }
    }

    /// <summary>
    /// Finds a control, invokes it, and requires it to have an observable <paramref name="effect"/> —
    /// the form every interactive check should take.
    /// <para>
    /// <see cref="CheckInvoke"/> only proves a control can be clicked without throwing, which a control that
    /// does nothing at all also satisfies. Prefer this: state what pressing it should change (the document
    /// re-rendered, the panel opened, the row disappeared) and let the journey fail when it doesn't.
    /// </para>
    /// </summary>
    protected void CheckDoes(string label, string automationId, Func<bool> effect, int seconds = 5) => Timed(label, () =>
    {
        if (CheckInvoke(label, automationId, seconds) is null) return false;   // absence already recorded
        _checks++;
        try
        {
            if (!effect()) NoteFailure(label, $"{label}: '{automationId}' was invoked but had no observable effect.");
        }
        catch (Exception ex)
        {
            NoteFailure(label, $"{label}: checking the effect of '{automationId}' threw {ex.GetType().Name}: {ex.Message}");
        }
        return true;
    });

    /// <summary>
    /// Finds a control and invokes (or clicks) it, recording any failure. Returns the element if found.
    /// <para>
    /// A <b>disabled</b> control is a failure, not a skip: pressing it could not do anything, so invoking it
    /// proves nothing. If the journey means to assert a control is unavailable in this state, assert that
    /// directly with <see cref="Check"/> instead of invoking it.
    /// </para>
    /// Prefer <see cref="CheckDoes"/> — this on its own does not assert the click achieved anything.
    /// </summary>
    protected AutomationElement? CheckInvoke(string label, string automationId, int seconds = 5) => Timed(label, () =>
    {
        var el = CheckPresent(label, automationId, seconds);
        if (el is null) return null;
        if (BlockedByModalQuestion(automationId)) return null;
        if (!el.IsEnabled)
        {
            NoteFailure(label, $"{label}: '{automationId}' is disabled — invoking it cannot do anything.");
            return el;
        }
        try
        {
            if (el.Patterns.Invoke.IsSupported) el.AsButton().Invoke();
            else el.Click();
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(150);
        }
        catch (Exception ex)
        {
            NoteFailure(label, $"{label}: invoking '{automationId}' threw {ex.GetType().Name}: {ex.Message}");
        }
        if (App.HasExited) _failures.Add($"{label}: app exited after invoking '{automationId}'.");
        return el;
    });

    /// <summary>Types <paramref name="text"/> into the AI bar once it takes input, checks it arrived whole, and sends it: true once the box
    /// has emptied, the request taken.</summary>
    protected bool AskTheAiBar(string text)
    {
        var bar = WaitForId("AiInputBox", 10);
        if (bar is null || !WaitForFs(() => bar.IsEnabled && MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("AiBar_Queue")) is null, 30)) return false;
        bar.Click();
        Keyboard.Type(text);
        Wait.UntilInputIsProcessed();
        if (!bar.AsTextBox().Text.Contains(text, StringComparison.Ordinal) || !InFront()) return false;
        Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.RETURN);
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => bar.AsTextBox().Text.Length == 0, 10);
    }

    /// <summary>Runs an arbitrary check, recording a failure if it throws or returns false.</summary>
    protected void Check(string label, Func<bool> assertion) => Timed(label, () =>
    {
        _checks++;
        try { if (!assertion()) NoteFailure(label, $"{label}: assertion returned false."); }
        catch (Exception ex) { NoteFailure(label, $"{label}: threw {ex.GetType().Name}: {ex.Message}"); }
        return true;
    });

    /// <summary>Ends the journey: says where its time went, then fails once listing every check that missed.</summary>
    protected void AssertJourney([System.Runtime.CompilerServices.CallerMemberName] string journey = "", bool appEnds = false)
    {
        ReportTimings(journey);
        var ended = App.HasExited && !appEnds ? "App exited during the journey." : null;
        ReportSkippedSteps();
        if (_failures.Count > 0)
            Assert.Fail($"{(ended is null ? "" : ended + " ")}{_failures.Count}/{_checks} control checks failed:\n  - " + string.Join("\n  - ", _failures));
        if (ended is not null) Assert.Fail(ended);
    }

    /// <summary>The journey's time from its first check to its last, and the checks it went on — each with the steps
    /// before it, where fixed sleeps and navigation show — to the output, and every check to <see cref="JourneyTimings"/>.</summary>
    private void ReportTimings(string journey)
    {
        var total = _laps.Aggregate(TimeSpan.Zero, (sum, lap) => sum + lap.Before + lap.Took);
        Console.WriteLine($"[timing] {journey}: {_laps.Count} checks in {total.TotalSeconds:F1} s; the slowest:");
        foreach (var (label, before, took) in _laps.OrderByDescending(l => l.Before + l.Took).Take(SlowestShown))
            Console.WriteLine($"[timing]   {took.TotalSeconds,5:F1} s in it, {before.TotalSeconds,5:F1} s before it — {label}");
        JourneyTimings.Record(GetType().Name, journey, _laps.Count, total, _failures.Count);
        JourneyTimings.RecordLaps(GetType().Name, journey, _laps);
    }

    /// <summary>
    /// True when the <c>ZoomChip</c> for <paramref name="pagePrefix"/> reads exactly
    /// <paramref name="expected"/> (e.g. "120%").
    /// <para>
    /// Exact, not a substring: "contains 120" also passes on 1200%, and — worse — a check that can pass
    /// without the zoom having moved is the one failure mode a zoom test exists to catch. The label is a
    /// TextBlock, so UIA reports its text as the element's Name.
    /// </para>
    /// </summary>
    protected bool ZoomLabelReads(string pagePrefix, string expected)
    {
        var label = WaitForId($"{pagePrefix}_ZoomLabel", 3);
        return label?.Name == expected;
    }

    /// <summary>
    /// A control by id in the shell window or, failing that, in any other top-level window this app owns — a
    /// Popup (a speed or save menu), a context menu, a fullscreen window. UIA reports each of those as its own
    /// window rather than under the shell. Only the app's windows are searched: a miss is usually being polled
    /// for, and a whole-desktop walk per poll costs seconds. Offscreen matches are returned too.
    /// </summary>
    protected AutomationElement? FindInAppWindows(string automationId) =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId))
        ?? Automation.GetDesktop()
                     .FindAllChildren(cf => cf.ByProcessId(App.ProcessId))
                     .Select(w => w.FindFirstDescendant(cf => cf.ByAutomationId(automationId)))
                     .FirstOrDefault(e => e is not null);

    /// <summary>
    /// Sets a text box's text, soft: false rather than an assertion when the box never appears or will not take
    /// it. Scrolls it into view first, because a box below the fold of a ScrollViewer reads as offscreen and
    /// <see cref="FileSystemUiTestBase.WaitForId"/> skips offscreen elements.
    /// </summary>
    protected bool TypeInto(string automationId, string text)
    {
        if (BlockedByModalQuestion(automationId)) return false;
        var box = WaitFor(() =>
        {
            var el = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
            try { el?.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView(); } catch { /* not scrollable — fine */ }
            return el;
        }, 8);
        if (box is null) return false;

        box.AsTextBox().Text = text;
        return WaitForFs(() => box.AsTextBox().Text == text, 2);
    }

    // ── Modal questions ───────────────────────────────────────────────────────────
    // The shell's confirmation and prompt are window-modal: while one is open the user can reach nothing
    // else in the window. Every helper below drives a control through its UIA pattern, which needs no
    // mouse and so passes straight through the scrim covering the page. Left unchecked that lets a journey
    // "press" a control nobody could get to, and every check after it reports on a window the user would
    // have been locked out of — which is not a pass, it is the test having stopped describing the app.

    /// <summary>The modal question's own controls: the only ones reachable while it is open.</summary>
    private static readonly string[] ModalOwnIds =
        ["Chrome_ConfirmOk", "Chrome_ConfirmCancel", "ShellPromptOk", "ShellPromptCancel", "ShellPromptBox"];

    /// <summary>
    /// True when a shell confirmation or prompt is open and <paramref name="automationId"/> is no part of
    /// it. Records the failure here, naming the question that was left open, because the enclosing check
    /// can only report that something returned false — and "returned false" is exactly what this looked
    /// like for as long as it went unnoticed.
    /// </summary>
    private bool BlockedByModalQuestion(string automationId)
    {
        if (ModalOwnIds.Contains(automationId, StringComparer.Ordinal)) return false;

        // One search for either answer: a search of the whole window costs about a third of a second, and this runs
        // before every press and toggle a journey makes.
        if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Chrome_ConfirmOk")
                                                   .Or(cf.ByAutomationId("ShellPromptOk"))) is null) return false;

        NoteFailure(automationId, $"'{automationId}' was driven while the shell's modal question was still open. "
                                + "Answer it in the journey first: a user could not have reached this control, so "
                                + "neither should the pass.");
        return true;
    }

    /// <summary>How many controls carry <paramref name="automationId"/> — for an id stamped on every row of a list.</summary>
    protected int CountOf(string automationId) =>
        MainWindow.FindAllDescendants(cf => cf.ByAutomationId(automationId)).Length;

    /// <summary>
    /// Invokes the <paramref name="index"/>th control carrying an id stamped on every row of a list (-1 = the last).
    /// Offscreen and transparent rows included: the pattern needs no mouse.
    /// </summary>
    protected bool PressNth(string automationId, int index)
    {
        if (BlockedByModalQuestion(automationId)) return false;
        var rows = MainWindow.FindAllDescendants(cf => cf.ByAutomationId(automationId));
        var i = index < 0 ? rows.Length - 1 : index;
        if (i < 0 || i >= rows.Length) return false;
        rows[i].AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// True when a control carrying <paramref name="automationId"/> is in the tree at all — on screen or not. For the
    /// editors inside a scrolling pane, where "offscreen" means "below the fold", not "absent".
    /// </summary>
    protected bool Exists(string automationId) =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is not null;

    /// <summary><see cref="CheckPresent"/> for a control that may sit below the fold of a scrolling pane.</summary>
    protected void CheckExists(string label, string automationId, int seconds = 5) =>
        Check($"{label} ('{automationId}' exists)", () => WaitForFs(() => Exists(automationId), Affordable(seconds)));

    /// <summary>
    /// Stops the journey, inconclusive, where the app offers <paramref name="what"/> for download at <paramref name="offer"/>: a
    /// journey's app downloads nothing, so whatever follows would only wait out its timeouts on a model that cannot arrive. It says
    /// the model folder lacks it, nothing about the app.
    /// </summary>
    protected void NeedsHere(string offer, string what)
    {
        if (FindInAppWindows(offer) is not null) Assert.Inconclusive($"The model folder holds no {what}: the app offers it for download, and a journey's app downloads nothing.");
    }

    /// <summary>The rows of the list carrying <paramref name="automationId"/>, or 0 when it is not there.</summary>
    protected int ListCount(string automationId) =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId))
                  ?.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).Length ?? 0;

    /// <summary>Sets a toggle (ToggleButton, CheckBox) to <paramref name="on"/> through its pattern. True once it reads so.</summary>
    protected bool SetToggle(string automationId, bool on)
    {
        if (BlockedByModalQuestion(automationId)) return false;
        var toggle = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId))?.Patterns.Toggle.PatternOrDefault;
        if (toggle is null) return false;
        var want = on ? FlaUI.Core.Definitions.ToggleState.On : FlaUI.Core.Definitions.ToggleState.Off;
        if (toggle.ToggleState.Value != want) toggle.Toggle();
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => toggle.ToggleState.Value == want, 2);
    }

    /// <summary>
    /// Presses a button in one of the app's own dialog windows (the file and folder pickers) and waits for the
    /// window to go. The dialog is modal and top-level, so it is searched for outside the shell window.
    /// </summary>
    protected bool PressInDialog(string automationId)
    {
        var button = WaitFor(() => FindInAppWindows(automationId), 5);
        if (button is null) return false;
        button.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => FindInAppWindows(automationId) is null, 5);
    }

    /// <summary>Selects a radio button, in the main window or any of the app's popups.</summary>
    protected bool SelectRadio(string automationId)
    {
        if (FindInAppWindows(automationId)?.Patterns.SelectionItem.PatternOrDefault is not { } radio) return false;
        radio.Select();
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => radio.IsSelected.Value, 3);
    }

    /// <summary>Types into a text box in a popup — <see cref="TypeInto"/> searches the main window only.</summary>
    protected bool TypeInPopup(string automationId, string text)
    {
        var box = FindInAppWindows(automationId);
        if (box is null) return false;
        box.AsTextBox().Text = text;
        return WaitForFs(() => box.AsTextBox().Text == text, 2);
    }

    // ── Menus ─────────────────────────────────────────────────────────────────────────────────────────────────
    // Every menu a journey drives — a context menu, a button's drop-down, a flyout — opens in a popup window of its own (AppPopups),
    // so its items are looked for there and nowhere else: a whole window's tree is slow to walk, and an item of a closed menu is
    // not one a person could pick.

    /// <summary>The middle of an element, to point at it.</summary>
    protected static System.Drawing.Point CentreOf(AutomationElement element)
    {
        var r = element.BoundingRectangle;
        return new System.Drawing.Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    /// <summary>Right-clicks at a point. What it opens is waited for by whatever looks for it (<see cref="MenuItemNamed"/>).</summary>
    protected static void RightClickAt(System.Drawing.Point at)
    {
        Mouse.MoveTo(at);
        Mouse.Click(MouseButton.Right);
        Wait.UntilInputIsProcessed();
    }

    /// <summary>A menu item by its text in a menu the app has open, waited for up to <paramref name="seconds"/>.</summary>
    protected AutomationElement? MenuItemNamed(string name, int seconds = 3) =>
        OpenMenuItemWhere(item => item.Properties.Name.ValueOrDefault == name, seconds);

    /// <summary>The items of every menu the app has open, in the order UI Automation lists them — none while no menu is open.</summary>
    protected IReadOnlyList<AutomationElement> OpenMenuItems()
    {
        try
        {
            return OpenPopups().SelectMany(popup => popup.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))).ToList();
        }
        catch (System.Runtime.InteropServices.COMException) { return []; }
        catch (FlaUI.Core.Exceptions.ElementNotAvailableException) { return []; }
    }

    /// <summary>
    /// Presses the first item of an open menu whose text contains <paramref name="label"/>, waiting up to five seconds for it — for
    /// a menu built in code, whose items carry no ids. True once it is pressed (<see cref="PressMenuItem"/>).
    /// </summary>
    protected bool PickMenuItem(string label) =>
        PressMenuItem(OpenMenuItemWhere(item => item.Properties.Name.ValueOrDefault?.Contains(label, StringComparison.Ordinal) == true, 5));

    /// <summary><see cref="PickMenuItem"/> by AutomationId — for a menu item whose label is translated.</summary>
    protected bool PickMenuItemById(string automationId) =>
        PressMenuItem(OpenMenuItemWhere(item => item.Properties.AutomationId.ValueOrDefault == automationId, 5));

    /// <summary>
    /// Presses a menu item through UI Automation, needing no pointer, as a screen reader presses one: a command is invoked, a
    /// submenu's header expanded. Both toolkits' menu items offer it — Avalonia's leaf items Invoke, its headers ExpandCollapse. False
    /// when there is no item or it offers neither, so a check reports the miss.
    /// </summary>
    protected static bool PressMenuItem(AutomationElement? item)
    {
        if (item is null) return false;
        if (item.Patterns.Invoke.PatternOrDefault is { } invoke) invoke.Invoke();
        else if (item.Patterns.ExpandCollapse.PatternOrDefault is { } submenu) submenu.Expand();
        else return false;
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>The first item of an open menu <paramref name="matches"/> accepts, waited for up to <paramref name="seconds"/>.</summary>
    private AutomationElement? OpenMenuItemWhere(Func<AutomationElement, bool> matches, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            try
            {
                if (OpenMenuItems().FirstOrDefault(matches) is { } hit) return hit;
            }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (FlaUI.Core.Exceptions.ElementNotAvailableException) { }
            if (DateTime.UtcNow >= deadline) return null;
            Thread.Sleep(100);
        }
    }

    /// <summary>True once no menu or popup of the app's is open, waiting up to <paramref name="seconds"/> for the last to go.</summary>
    protected bool NoMenuOpen(int seconds = 3)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (OpenPopups().Any())
        {
            if (DateTime.UtcNow >= deadline) return false;
            Thread.Sleep(100);
        }
        return true;
    }

    /// <summary>The menus and popups the app has open, WPF's and Avalonia's alike (<see cref="AppPopups"/>).</summary>
    private IReadOnlyList<AutomationElement> OpenPopups() => AppPopups.Open(Automation, App.ProcessId);

    /// <summary>
    /// The window's part of the screen, saved under the run's own folder (TestTemp), in <paramref name="folder"/> — for what opens over the window, which
    /// a capture of the window leaves out: a context menu is a popup of its own. Only the window's own area is taken, never
    /// the rest of the desktop.
    /// </summary>
    protected void ShootWindowArea(string folder, string name)
    {
        var dir = Path.Combine(TestTemp.Root, folder);
        Directory.CreateDirectory(dir);
        Capture.Rectangle(MainWindow.BoundingRectangle).ToFile(Path.Combine(dir, $"{name}.png"));
        Console.WriteLine($"[shot] {Path.Combine(dir, name)}.png");
    }

    /// <summary>
    /// A section row's visible label. The row's own automation Name is not dependable: the list binds
    /// view-models through an ItemTemplate, so a container may report the view-model rather than the text
    /// the user reads. The TextBlock inside it is the thing that actually shows the section name.
    /// </summary>
    protected static string Label(AutomationElement row)
    {
        if (!string.IsNullOrWhiteSpace(row.Name)) return row.Name;
        return row.FindAllDescendants()
                  .Select(d => d.Name ?? string.Empty)
                  .FirstOrDefault(n => n.Length > 0) ?? string.Empty;
    }

    /// <summary>
    /// Selects a section by label, scrolling the list until it is realised.
    /// <para>
    /// The scroll is not optional. The list virtualises, so only the rows currently on screen exist in the
    /// automation tree — and "About" is deliberately sorted to the very bottom, below every feature's
    /// section. Querying the children once finds everything except the row a journey most needs.
    /// </para>
    /// </summary>
    /// <param name="contentId">An id the section shows once selected, accepted as proof it was reached
    /// when the row itself does not report its label.</param>
    protected void SelectSection(AutomationElement list, string label, string? contentId = null)
    {
        if (FindSection(list, label) is { } target)
        {
            target.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
            target.Patterns.SelectionItem.PatternOrDefault?.Select();
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(250);
            return;
        }

        var seen = string.Join(" | ", list.FindAllChildren().Select(Label));
        Check($"'{label}' section reachable (rows seen: {seen})",
              () => contentId is not null && WaitForId(contentId, 3) is not null);
    }

    private static AutomationElement? FindSection(AutomationElement list, string label)
    {
        bool Matches(AutomationElement r) =>
            Label(r).StartsWith(label, StringComparison.OrdinalIgnoreCase);

        var found = list.FindAllChildren().FirstOrDefault(Matches);
        if (found is not null) return found;

        // A list whose scroll pattern works (WPF's) is paged through it. Avalonia's list reports none it can act on, so it is walked
        // as a keyboard user walks it: the focus on a row, then Page Down, each press moving the focus a page on and the list
        // scrolling the row it lands on into view.
        var scroll = list.Patterns.Scroll.PatternOrDefault;
        if (scroll is not null && scroll.VerticallyScrollable.Value)
        {
            for (var i = 0; i < 12; i++)
            {
                scroll.Scroll(FlaUI.Core.Definitions.ScrollAmount.NoAmount,
                              FlaUI.Core.Definitions.ScrollAmount.LargeIncrement);
                Wait.UntilInputIsProcessed();
                System.Threading.Thread.Sleep(120);

                found = list.FindAllChildren().FirstOrDefault(Matches);
                if (found is not null) return found;

                if (scroll.VerticalScrollPercent.Value >= 99.0) break;
            }
            return null;
        }

        if (list.FindAllChildren().FirstOrDefault(r => r.ControlType == ControlType.ListItem) is not { } row) return null;
        row.Focus();
        var rows = string.Join("|", list.FindAllChildren().Select(Label));
        for (var i = 0; i < 12; i++)
        {
            Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.NEXT);
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(120);

            found = list.FindAllChildren().FirstOrDefault(Matches);
            if (found is not null) return found;

            // At the bottom a press changes nothing.
            var now = string.Join("|", list.FindAllChildren().Select(Label));
            if (now == rows) break;
            rows = now;
        }
        return null;
    }

    protected void ClickId(string automationId)
    {
        var element = WaitForId(automationId, 5);
        Assert.IsNotNull(element, $"'{automationId}' is on screen to click");
        element!.Click();
        Wait.UntilInputIsProcessed();
    }

    /// <summary>The text on the clipboard, read as the app wrote it.</summary>
    protected static string? ClipboardText()
    {
        string? text = null;
        var thread = new Thread(() => text = Clipboard.ContainsText() ? Clipboard.GetText() : null);
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return text;
    }
}
