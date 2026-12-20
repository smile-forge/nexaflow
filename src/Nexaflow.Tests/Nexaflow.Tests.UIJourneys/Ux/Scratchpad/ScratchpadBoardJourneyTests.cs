using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Scratchpad's board, kept and cleared by its settings. With the settings as they come, a note left on the board past its time
/// moves itself to the recycle bin, a note thrown away twenty days ago stays there, and a new note counts down two hours until it is
/// pinned. What is pasted onto the board becomes the note its kind makes: a picture shown, a file linked, a web address, and words as
/// they were written. Then, set in Options to give a note thirty minutes and keep the bin fifteen days, the Scratchpad opened after has
/// let the twenty-day-old note go and counts a new note down from thirty minutes.
/// <para>
/// A note runs out on the board's minute tick, so its move to the bin is checked last of the first board, a minute after it opened.
/// Each note's words are read from its text surface, which answers UI Automation with the note's Markdown.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("scratchpad")]
public class ScratchpadBoardJourneyTests : OptionsOverlayJourney
{
    /// <summary>The words of a note left on the board past its time, as the bin labels it.</summary>
    private const string RanOut = "Ran out";

    /// <summary>The words of a note thrown away twenty days ago, as the bin labels it.</summary>
    private const string LongGone = "Long gone";

    private const string Pasted = "Some **bold** words";

    private const string Address = "https://example.com/scratch";

    /// <summary>A note already past its time on the board, and one in the bin since twenty days ago.</summary>
    protected override void SeedConfig(string configDir)
    {
        var root = Path.Combine(configDir, "Scratchpad");
        Seed(Path.Combine(root, "postits"), RanOut, DateTimeOffset.Now.AddMinutes(-1));
        Seed(Path.Combine(root, "recyclebin"), LongGone, DateTimeOffset.Now.AddDays(-20));
    }

    [TestMethod]
    [JourneyCovers("node:scratchpad-config")]
    [JourneyCovers("node:scratchpad-expiry")]
    [JourneyCovers("node:postit-content-types")]
    [JourneyCovers("config:ScratchpadConfig.NoteLifetime")]
    [JourneyCovers("config:ScratchpadConfig.RecycleBinRetention")]
    public void A_note_runs_out_to_the_bin_the_bin_keeps_what_its_setting_says_and_what_is_pasted_becomes_its_kind_of_note()
    {
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "The app did not open on the file browser.");

        // ── The board, as its settings come ──────────────────────────────────────
        Check("'/Scratchpad' opens the board", () => AskTheAiBar("/Scratchpad") && WaitForId("ScratchpadView", 15) is not null);
        var opened = DateTime.UtcNow;
        Check("The note left past its time says it has run out", () => WaitForFs(() => PinsRead("⏰"), 5));

        CheckDoes("A new note", "Scratchpad_AddNote", () => WaitForFs(() => PinsRead("⏱ 1h 59m"), 5));
        Check("counts down the two hours a note is given", () => PinsRead("⏱ 1h 59m"));
        Check("and pinned, stops counting", () => PressPin("⏱ 1h 59m") && WaitForFs(() => PinsRead("📌") && !PinsRead("⏱ 1h 59m"), 3));

        // ── What is pasted ───────────────────────────────────────────────────────
        var picture = TestSampleData.Files("images").First(file => Path.GetExtension(file) is ".png" or ".jpg" or ".jpeg");
        var linked = Path.Combine(TestTemp.CreateSubdirectory("scratchpad-paste-").FullName, "linked-notes.txt");
        File.WriteAllText(linked, "Kept beside the board.");

        Check("A picture and a file pasted together make a note each", () =>
            PasteOntoTheBoard(() => PutFilesOnTheClipboard(picture, linked), adds: 2));
        Check("the picture shown in its note", () => Notes().Any(note => note.StartsWith("![")));
        Check("the file linked from its note", () => Notes().Any(note => note.Contains("linked-notes.txt") && note.Contains("file:")));
        Check("A web address pasted makes a note of it", () =>
            PasteOntoTheBoard(() => PutTextOnTheClipboard(Address), adds: 1) && Notes().Any(note => note.Contains(Address)));
        Check("Words pasted make a note of them, as they were written", () =>
            PasteOntoTheBoard(() => PutTextOnTheClipboard(Pasted), adds: 1) && Notes().Any(note => note.Contains(Pasted)));

        // ── Running out, and the bin as it comes ─────────────────────────────────
        CheckInvoke("The recycle bin opens", "Scratchpad_RecycleBin");
        Check("Within the board's minute, the note past its time has moved itself to the bin", () =>
            WaitForFs(() => InTheBin(RanOut), (int)Math.Max(5, 75 - (DateTime.UtcNow - opened).TotalSeconds)) && !PinsRead("⏰"));
        Check("and the note thrown away twenty days ago is still there, the bin keeping thirty", () => InTheBin(LongGone));
        CheckInvoke("The board closes", "CloseTab_Scratchpad");

        // ── Options → Scratchpad ─────────────────────────────────────────────────
        var list = OpenOptions();
        SelectSection(list, "Scratchpad", "cfg_NoteLifetime");
        Check("New note lifetime: 30 minutes", () => ChooseSetting("cfg_NoteLifetime", "30 minutes"));
        Check("Recycle bin retention: 15 days", () => ChooseSetting("cfg_RecycleBinRetention", "15 days"));
        Check("Save keeps them and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();

        // ── The board opened after ───────────────────────────────────────────────
        Check("'/Scratchpad' opens the board again", () => AskTheAiBar("/Scratchpad") && WaitForId("ScratchpadView", 15) is not null);
        CheckInvoke("Its recycle bin opens", "Scratchpad_RecycleBin");
        Check("The bin now keeps fifteen days, so the twenty-day-old note is gone", () =>
            WaitForFs(() => InTheBin(RanOut), 5) && !InTheBin(LongGone));
        CheckDoes("A new note", "Scratchpad_AddNote", () => WaitForFs(() => PinsRead("⏱ 29m"), 5));
        Check("counts down thirty minutes", () => PinsRead("⏱ 29m"));

        AssertJourney();
    }

    // ── The board, as UI Automation reads it ─────────────────────────────────────

    /// <summary>Whether a note's timer on the board reads <paramref name="text"/>.</summary>
    private bool PinsRead(string text) => Pins().Any(pin => pin.Name == text);

    private IReadOnlyList<AutomationElement> Pins() =>
        WaitForId("Scratchpad_Canvas", 1)?.FindAllDescendants(cf => cf.ByAutomationId("Scratchpad_NotePin")) ?? [];

    /// <summary>Presses the timer of the note whose timer reads <paramref name="text"/>.</summary>
    private bool PressPin(string text)
    {
        if (Pins().FirstOrDefault(pin => pin.Name == text) is not { } pin) return false;
        pin.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>Every note's words on the board, as the Markdown its text surface holds.</summary>
    private IReadOnlyList<string> Notes()
    {
        if (WaitForId("Scratchpad_Canvas", 1) is not { } canvas) return [];
        var notes = new List<string>();
        foreach (var surface in canvas.FindAllDescendants(cf => cf.ByClassName("NexaTextSurface")))
        {
            try { notes.Add(surface.Patterns.Text.Pattern.DocumentRange.GetText(-1).ReplaceLineEndings("\n")); }
            catch { }
        }
        return notes;
    }

    /// <summary>Whether the open recycle bin lists a note labelled <paramref name="label"/>.</summary>
    private bool InTheBin(string label) =>
        WaitForId("ScratchpadView", 1)?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text))
                                       .Any(text => text.Name == label) == true;

    /// <summary>
    /// Puts something on the clipboard, gives the board the keyboard by a click on its empty corner, pastes, and says whether
    /// <paramref name="adds"/> notes joined the board.
    /// </summary>
    private bool PasteOntoTheBoard(Action put, int adds)
    {
        if (WaitForId("Scratchpad_Canvas", 5) is not { } canvas) return false;
        var before = Notes().Count;
        put();

        var corner = canvas.BoundingRectangle;
        Mouse.Click(new System.Drawing.Point(corner.Left + 30, corner.Bottom - 30));
        Wait.UntilInputIsProcessed();
        PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V);
        return WaitForFs(() => Notes().Count == before + adds, 5);
    }

    // ── Seeding and the clipboard ────────────────────────────────────────────────

    /// <summary>A note as the board's store writes one, whose time ran out at <paramref name="when"/>.</summary>
    private static void Seed(string folder, string words, DateTimeOffset when)
    {
        Directory.CreateDirectory(folder);
        var id = Guid.NewGuid();
        File.WriteAllText(Path.Combine(folder, $"{id}.json"), JsonSerializer.Serialize(new
        {
            Id = id, Content = words, X = 120.0, Y = 120.0, Width = 200.0, Height = 200.0, Rotation = 0.0, ZIndex = 1,
            Color = "Yellow", Shape = "Rounded", CreatedAt = when.AddHours(-2), ExpiresAt = when,
        }));
    }

    private static void PutFilesOnTheClipboard(params string[] files) => OnClipboardThread(() =>
    {
        var list = new StringCollection();
        list.AddRange(files);
        Clipboard.SetFileDropList(list);
    });

    private static void PutTextOnTheClipboard(string text) => OnClipboardThread(() => Clipboard.SetText(text));

    private static void OnClipboardThread(Action act)
    {
        var thread = new Thread(() => act());
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }
}
