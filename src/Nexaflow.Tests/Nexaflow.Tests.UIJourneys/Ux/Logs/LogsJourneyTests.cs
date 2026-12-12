using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Logs page does what it is for, end to end. A plain log opened through <b>As Log</b> is read as plain text and counted; its level
/// washes, tail toggles and line numbers answer; a "?" search from the AI bar finds its error and steps through it, and a search for what
/// it lacks says so with nothing to step; a filter pattern and a time range set and clear. A log of JSON lines is read as JSON. A log a
/// program is still writing takes up the lines appended to it.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("log-viewer")]
public class LogsJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("log-viewer-ui")]
    [JourneyCovers("node:open-actions")]
    [JourneyCovers("node:log-viewer-parser")]
    [JourneyCovers("node:log-viewer-search")]
    [JourneyCovers("node:log-viewer-watch")]
    public void A_log_is_read_searched_filtered_and_followed_as_it_grows()
    {
        var view = OpenFileVia(TestSampleData.Path("logs"), "app_short.log", "ShowLogAction", "LogView");
        Assert.IsNotNull(view, "LogView did not open via the 'As Log' action.");

        Check("Its seven lines are counted", () => StatusReads("Log_Lines", "7 lines"));
        Check("It is read as plain text", () => WaitForFs(() => WaitForId("Log_Format", 1)?.Name is { Length: > 0 } f && f != "JSON", 5));

        // Level washes, the tail's toggles and the line numbers are view-only, so they answer without changing the file.
        CheckPresent("The log", "Log_Document");
        CheckPresent("What it is read in", "Log_Encoding");
        CheckInvoke("FATAL wash", "Log_HighlightFatal");
        CheckInvoke("ERROR wash", "Log_HighlightError");
        CheckInvoke("WARN wash", "Log_HighlightWarning");
        CheckInvoke("INFO wash", "Log_HighlightInfo");
        CheckInvoke("DEBUG wash", "Log_HighlightDebug");
        Check("A highlight term is taken, and cleared", () => TypeInto("Log_HighlightTerm", "ollama") && TypeInto("Log_HighlightTerm", string.Empty));
        CheckInvoke("Pause", "Log_Pause");
        CheckInvoke("Follow", "Log_Follow");
        Check("Copy waits for a line to be picked", () => WaitForId("Log_CopySelected", 3)?.IsEnabled == false);
        CheckInvoke("Line numbers off", "Log_LineNumbers");
        CheckInvoke("Line numbers on", "Log_LineNumbers");

        // ── "?" from the AI bar ───────────────────────────────────────────────
        Check("'?failed' finds the error line, with a match to step to", () =>
            AskTheAiBar("?failed") && WaitForId("Log_SearchNext", 5) is not null);
        CheckInvoke("Next match", "Log_SearchNext");
        CheckDoes("Clearing the search puts the chip away", "Log_SearchClear", () => WaitForGone("Log_SearchStatus"));
        Check("'?nowhere-in-this-log' says nothing matched, with nothing to step to", () =>
            AskTheAiBar("?nowhere-in-this-log") && WaitForId("Log_SearchStatus", 5) is not null && !Exists("Log_SearchNext"));
        CheckInvoke("And clears", "Log_SearchClear");

        // ── Filter and time range ─────────────────────────────────────────────
        Check("A filter pattern activates the filter", () => TypeInto("Log_FilterRegex", "ERROR") && WaitFor(() => WaitForId("Log_ClearFilter", 1), 3) is not null);
        CheckDoes("Clear filter empties the pattern", "Log_ClearFilter",
                  () => WaitForFs(() => WaitForId("Log_FilterRegex", 1)?.AsTextBox().Text.Length == 0, 3));
        Check("The clear cross goes with the filter", () => WaitForGone("Log_ClearFilter"));
        Check("A timestamped log offers its time range", () => Exists("Log_FilterStartDate") && Exists("Log_FilterEndDate") && Exists("Log_FilterEndTime"));
        Check("The range takes a start time", () => TypeInto("Log_FilterStartTime", "09:00:05"));
        CheckInvoke("Apply time range", "Log_ApplyTimeFilter");
        CheckDoes("Clear time range empties the start time", "Log_ClearTimeFilter",
                  () => WaitForFs(() => WaitForId("Log_FilterStartTime", 1)?.AsTextBox().Text.Length == 0, 3));

        CheckInvoke("Zoom label (opens the preset list)", "Log_ZoomLabel");
        Check("Zoom presets open", () => WaitForId("Log_Zoom100", 3) is not null && Exists("Log_Zoom80"));
        CheckDoes("Zoom 120% is picked, and the list closes", "Log_Zoom120", () => WaitForId("Log_Zoom100", 2) is null);
        Check("The label says the size picked", () => WaitForId("Log_ZoomLabel", 3)?.Name?.Contains("120") == true);

        // ── JSON lines ────────────────────────────────────────────────────────
        Check("A log of JSON lines opens", () =>
            OpenFileVia(TestSampleData.Path("logs"), "app_structured.log", "ShowLogAction", "LogView") is not null);
        Check("It is read as JSON", () => StatusReads("Log_Format", "JSON"));

        // ── A log still being written ─────────────────────────────────────────
        var folder = TestTemp.CreateSubdirectory("ux-log-").FullName;
        var live = Path.Combine(folder, "live.log");
        File.WriteAllLines(live, Enumerable.Range(1, 3).Select(i => $"2026-06-18 10:00:0{i}.000 INFO  line {i}"));
        Check("A log being written opens", () => OpenFileVia(folder, "live.log", "ShowLogAction", "LogView") is not null);
        Check("Its three lines are counted", () => StatusReads("Log_Lines", "3 lines"));
        Check("Two lines appended to it are taken up", () =>
        {
            using (var w = new StreamWriter(new FileStream(live, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)))
            {
                w.WriteLine("2026-06-18 10:00:04.000 WARN  line 4");
                w.WriteLine("2026-06-18 10:00:05.000 ERROR line 5");
            }
            return StatusReads("Log_Lines", "5 lines", 10);
        });

        AssertJourney();
    }

    /// <summary>Waits for a status bar element, named by what it says, to read <paramref name="text"/>.</summary>
    private bool StatusReads(string automationId, string text, int seconds = 5) =>
        WaitForFs(() => WaitForId(automationId, 1)?.Name == text, seconds);
}
