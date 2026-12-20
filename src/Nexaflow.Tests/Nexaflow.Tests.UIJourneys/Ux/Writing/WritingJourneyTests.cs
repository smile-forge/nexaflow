using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Writing page, end to end, from one launch. It opens from a deep link to the second of two headings of the same name and shows
/// that one in the middle of the page; written in there, the page stays where it stood. A '?' search from the AI bar brings what it
/// finds onto the rendered page without leaving it, and selects it in the source. A link to a place in another document opens that
/// document at the place. In a list, Enter starts the next item and ends the list on an empty one; HTML pasted from another program is
/// written as Markdown; what is copied goes on the clipboard as its words and marked up; and Save as writes the document as it now is
/// to a new file, which the tab becomes, leaving the file it was opened from as it was. Then a file written in is changed on disk by
/// another program: what the reader wrote stays, the banner offers the file as it now is, and Reload asks before losing it. A text file
/// opened As Writing opens read-only, and Edit starts and stops editing it; a rich-text document and a Word document are written in once
/// editing, and stopped with a word not saved, ask before it is lost.
/// <para>
/// The page's surface answers UI Automation's Text pattern with the document's source, so what it holds is read as Markdown; where
/// something is drawn is read from the bounds of its range, against the surface's own.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("writing")]
public class WritingJourneyTests : UiJourneyTestBase
{
    /// <summary>Words only the last line of the deep-linked document holds, far below where it opens.</summary>
    private const string Needle = "needle-at-the-end";

    /// <summary>What the clipboard's HTML is pasted as.</summary>
    private const string Pasted = "Some **bold** and a [link](https://example.com/)";

    private string? _folder;

    /// <summary>The run's own folder, holding every document the journey opens and writes.</summary>
    private string Folder => _folder ??= TestTemp.CreateSubdirectory("nexaflow-writing-").FullName;

    protected override string? LaunchTabKind => "Writing";

    /// <summary>
    /// A document with two headings called Details, one under each part, opened from a deep link to the second: each has words of
    /// its own beneath it, and enough written around them that the page cannot show both at once.
    /// </summary>
    protected override IReadOnlyDictionary<string, string> LaunchTabParams
    {
        get
        {
            var deep = Path.Combine(Folder, "deep.md");
            File.WriteAllText(deep, "# Part one\n\n## Details\n\nOne's details.\n\n" + Filler("one", 30)
                                  + "# Part two\n\n" + Filler("two", 30)
                                  + "## Details\n\nTwo's details.\n\n" + Filler("after", 60)
                                  + $"The last line holds the {Needle}.\n");
            return new Dictionary<string, string> { ["path"] = deep, ["heading"] = "Part two > Details" };
        }
    }


    [TestMethod]
    [JourneyCovers("node:markdown-heading-scroll")]
    [JourneyCovers("node:markdown-scroll-anchor")]
    [JourneyCovers("node:markdown-find")]
    [JourneyCovers("node:markdown-links")]
    [JourneyCovers("node:markdown-block-model")]
    [JourneyCovers("node:markdown-paste")]
    [JourneyCovers("node:markdown-copy")]
    [JourneyCovers("node:markdown-save-as")]
    [CoversNode("writing-changed-banner")]
    [CoversNode("writing-edit-toggle")]
    [JourneyCovers("node:writing-file-watch")]
    [JourneyCovers("node:writing-as-writing")]
    [JourneyCovers("node:writing-editing")]
    [CoversNode("writing-rtf")]
    [CoversNode("writing-docx")]
    [JourneyCovers("node:writing-formats")]
    public void A_document_is_landed_in_searched_followed_written_pasted_copied_saved_as_and_reloaded_and_every_format_is_written_in()
    {
        Assert.IsNotNull(WaitForId("WritingView", 15), "The Writing tab did not open on the document it was launched with.");

        // ── Landing where a deep link says, and staying there while written in ─────
        Check("Opened from a deep link to 'Part two > Details', it shows that heading's words, not the first Details'", () =>
                        WaitForFs(() => OnPage("Two's details.") && !OnPage("One's details."), 10));
            Check("and brings that heading to the middle of the page", () =>
                WaitForFs(() => DownThePage("## Details", after: "# Part two") is >= 0.35 and <= 0.65, 5));
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        double? stood = null;
        Check("Written in there, the page stays where it stood", () =>
            (stood = Top("Two's details.")) is not null
            && CaretAfter("Writing_Editor", "Two's details.") && Typed(" Written here.")
            && WaitForFs(() => Whole("Writing_Editor").Contains("Two's details. Written here.")
                               && Top("Two's details.") is { } now && Math.Abs(now - stood.Value) < 4, 5));

        // ── '?' from the AI bar, on each surface ─────────────────────────────────
        Check($"'?{Needle}' from the AI bar brings what it finds onto the rendered page", () =>
            !OnPage(Needle) && AskTheAiBar("?" + Needle) && WaitForFs(() => OnPage(Needle), 5));
        Check("without leaving the rendered page for the source", () => WaitForId("Writing_SourceBox", 1) is null && Exists("Writing_Editor"));
        Check("and a screen reader is told it is what is on the screen, not the start", () =>
            Shown("Writing_Editor") is { } shown && shown.Contains(Needle) && !shown.Contains("One's details."));
        Check("In the source, the same search selects what it finds", () =>
            SetViewMode(2) && WaitForId("Writing_SourceBox", 3) is not null
            && AskTheAiBar("?" + Needle) && WaitForFs(() => Selected("Writing_SourceBox") == Needle, 5));
        Check("Rendered again", () => SetViewMode(0) && WaitForId("Writing_Editor", 3) is not null);

        // ── A link to a place in another document ────────────────────────────────
        var other = Path.Combine(Folder, "other.md");
        File.WriteAllText(other, "# First part\n\nFirst part's words.\n\n" + Filler("first", 40)
                               + "# Second part\n\nSecond part's words.\n\n" + Filler("second", 60));
        File.WriteAllText(Path.Combine(Folder, "links.md"),
                          $"# Links\n\nRead [the other notes]({new Uri(other).AbsoluteUri}#heading:second-part) next.\n");
        Check("A document holding a link opens", () => OpenFileVia(Folder, "links.md", "AsWritingAction", "WritingView") is not null);
        Check("Pressing the link opens the document it names, in a tab of its own", () =>
            WaitForFs(() => OnPage("the other notes"), 5) && ClickOnWords("Writing_Editor", "the other notes")
            && WaitForFs(() => FrontTabName()?.Contains("other.md") == true, 10));
        Check("showing the place the link names", () =>
            WaitForFs(() => OnPage("Second part's words.") && !OnPage("First part's words."), 10));

        // ── Keys, a paste and a copy, in a list ──────────────────────────────────
        var keys = Path.Combine(Folder, "keys.md");
        const string keysText = "# Keys\n\n- one";
        File.WriteAllText(keys, keysText);
        Check("A document holding a list opens", () => OpenFileVia(Folder, "keys.md", "AsWritingAction", "WritingView") is not null);
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        Check("At the end of the item, Enter starts the next; typed in, and Enter on an empty one, the list ends", () =>
        {
            if (!CaretAfter("Writing_Editor", "one")) return false;
            Pressed(VirtualKeyShort.RETURN);
            Typed("two");
            Pressed(VirtualKeyShort.RETURN);
            Pressed(VirtualKeyShort.RETURN);
            Typed("after");
            return Holds("Writing_Editor", "- one\n- two\n\nafter");
        });
        Check("HTML pasted from another program is written where the caret stands, as Markdown", () =>
        {
            PressKey(VirtualKeyShort.RETURN);
            PutHtmlOnTheClipboard("Some <strong>bold</strong> and a <a href=\"https://example.com/\">link</a>", "Pasted as plain words");
            PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V);
            return WaitForFs(() => Whole("Writing_Editor").Contains("after\n\n" + Pasted), 5);
        });

        Check("What is copied goes on the clipboard as the words a reader sees", () =>
        {
            ClearClipboard();
            if (!SelectWords("Writing_Editor", Pasted)) return false;
            PressChord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_C);
            return WaitForFs(() => ClipboardText()?.Trim() == "Some bold and a link", 5);
        });
        Check("and marked up, so a mail or a word processor keeps it bold and linked", () =>
            ClipboardHtml() is { } html && html.Contains("<strong>bold</strong>") && html.Contains("https://example.com/"));

        // ── Save as ──────────────────────────────────────────────────────────────
        var copy = Path.Combine(Folder, "keys-copy.md");
        var held = Whole("Writing_Editor");
        Check("Save as asks where to write it", () =>
            PressNth("Writing_SaveAs", 0) && WaitFor(() => FindInAppWindows("FileBrowser_Name"), 10) is not null);
        Check("Markdown is picked to save it as, and a new name typed", () =>
            PickSaveType("Markdown (*.md)") && NameTheFile("keys-copy"));
        Check("Saving writes the document, as it now is, to the new file", () =>
            PressInDialog("FileBrowser_Ok")
            && WaitForFs(() => File.Exists(copy) && ReadShared(copy).TrimEnd('\n') == held.TrimEnd('\n') && held.Contains(Pasted), 10));
        Check("The tab is that file now", () => WaitForFs(() => FrontTabName()?.Contains("keys-copy") == true, 5));
        Check("and the file it was opened from is as it was", () => ReadShared(keys) == keysText);

        // ── A file written in, changed on disk by another program ────────────────
        var changed = Path.Combine(Folder, "changed.md");
        File.WriteAllText(changed, "# Changed\n\nWritten before.\n");
        Check("A Markdown file opened As Writing opens on a Writing page", () =>
            OpenFileVia(Folder, "changed.md", "AsWritingAction", "WritingView") is not null);
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        Check("Written in, it holds what the reader wrote", () =>
            CaretAfter("Writing_Editor", "Written before.") && Typed(" More words.") && Holds("Writing_Editor", "Written before. More words."));

        Check("Another program can write the file while it is open being edited", () => WrittenElsewhere(changed, "# Changed\n\nWritten elsewhere.\n"));

        CheckPresent("The banner offers the file as it now is", "Writing_Reload", 15);
        Check("while what the reader wrote stays", () => Whole("Writing_Editor").Contains("More words."));
        CheckInvoke("Reload", "Writing_Reload");
        Check("Reloading asks before losing what was written", () => PressInDialog("Chrome_ConfirmOk"));
        Check("The file read again, the banner goes and the page holds the file as it now is", () =>
            WaitForFs(() => WaitForId("Writing_Reload", 1) is null && Whole("Writing_Editor").Contains("Written elsewhere."), 5));

        // ── Every other format the page opens ────────────────────────────────────
        File.WriteAllText(Path.Combine(Folder, "notes.txt"), "Notes kept as plain text.\nA second line.\n");
        var page = OpenFileVia(Folder, "notes.txt", "AsWritingAction", "WritingView");
        Check("A text file opened As Writing opens on a Writing page", () => page is not null);
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        CheckInvoke("Edit again stops, nothing written to ask about", "Writing_Edit");

        var rich = OpenFileVia(TestSampleData.Path("rtf"), "sample.rtf", "ShowRtfAction", "WritingView");
        Check("A rich-text document opens on a Writing page through As rich text", () => rich is not null);
        CheckPresent("The drawn document", "Writing_Editor");
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        Check("A word is written into the document", () =>
        {
            var editor = WaitForId("Writing_Editor", 5);
            if (editor is null) return false;
            editor.Click();
            Keyboard.Type("Written ");
            Wait.UntilInputIsProcessed();
            return true;
        });
        CheckInvoke("Edit again stops editing", "Writing_Edit");
        Check("Stopping with a word not saved asks before it is lost", () => PressInDialog("Chrome_ConfirmOk"));

        var word = OpenFileVia(TestSampleData.Path("office"), "text.docx", "ShowDocxAction", "WritingView");
        Check("A Word document opens on a Writing page through As Word document", () => word is not null);
        CheckPresent("The document drawn on its pages", "Writing_Editor");
        CheckInvoke("Edit starts editing it", "Writing_Edit");
        Check("A word is written into the document", () =>
        {
            var editor = WaitForId("Writing_Editor", 5);
            if (editor is null) return false;
            editor.Click();
            Keyboard.Type("Written ");
            Wait.UntilInputIsProcessed();
            return true;
        });
        CheckPresent("The formatting bar it is written with, once the caret stands in it", "Writing_Formatting");
        CheckInvoke("Edit again stops editing", "Writing_Edit");
        Check("Stopping with a word not saved asks before it is lost", () => PressInDialog("Chrome_ConfirmOk"));

        AssertJourney();
    }

    // ── The page's surfaces, as UI Automation reads them ─────────────────────────

    private AutomationElement? Surface(string automationId) => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId));

    /// <summary>Whether the first place the document says <paramref name="words"/> is drawn on the page the rendered surface shows.</summary>
    private bool OnPage(string words) => Top(words) is not null;

    /// <summary>
    /// The top, on the screen, of the first place the document says <paramref name="words"/>, where it is drawn on the page the rendered
    /// surface shows; null where it is drawn above or below it, or not at all.
    /// </summary>
    private double? Top(string words)
    {
        if (Surface("Writing_Editor") is not { } editor) return null;
        try
        {
            if (editor.Patterns.Text.Pattern.DocumentRange.FindText(words, false, false) is not { } range) return null;
            if (range.GetBoundingRectangles() is not [var box, ..]) return null;

            var page = editor.BoundingRectangle;
            var middle = box.Y + box.Height / 2.0;
            return middle >= page.Top && middle <= page.Bottom ? box.Y : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// How far down the page the rendered surface shows the first place the document says <paramref name="words"/> after it says
    /// <paramref name="after"/> is drawn, from nought at the page's top to one at its bottom, measured at its middle; null where it is not
    /// drawn on the page.
    /// </summary>
    private double? DownThePage(string words, string after)
    {
        if (Surface("Writing_Editor") is not { } editor) return null;
        try
        {
            var document = editor.Patterns.Text.Pattern.DocumentRange;
            if (document.FindText(after, false, false) is not { } before) return null;
            var rest = document.Clone();
            rest.MoveEndpointByRange(TextPatternRangeEndpoint.Start, before, TextPatternRangeEndpoint.End);
            if (rest.FindText(words, false, false)?.GetBoundingRectangles() is not [var box, ..]) return null;

            var page = editor.BoundingRectangle;
            var down = (box.Y + box.Height / 2.0 - page.Top) / page.Height;
            return down is >= 0 and <= 1 ? down : null;
        }
        catch { return null; }
    }

    /// <summary>The whole of what a surface holds: the document's source.</summary>
    private string Whole(string automationId)
    {
        try { return Surface(automationId)?.Patterns.Text.Pattern.DocumentRange.GetText(-1).ReplaceLineEndings("\n") ?? string.Empty; }
        catch { return string.Empty; }
    }

    /// <summary>What the surface tells a screen reader is on its screen; null where it says nothing.</summary>
    private string? Shown(string automationId)
    {
        try { return Surface(automationId)?.Patterns.Text.Pattern.GetVisibleRanges() is [var range, ..] ? range.GetText(-1) : null; }
        catch { return null; }
    }

    /// <summary>Whether a surface's document comes to hold <paramref name="written"/>; where it does not, what it does hold is written out.</summary>
    private bool Holds(string automationId, string written)
    {
        if (WaitForFs(() => Whole(automationId).Contains(written), 5)) return true;
        Console.WriteLine($"{automationId} holds: {Whole(automationId).ReplaceLineEndings("\\n")}");
        return false;
    }

    /// <summary>What is selected on a surface, or null where it cannot say.</summary>
    private string? Selected(string automationId)
    {
        try { return Surface(automationId)?.Patterns.Text.Pattern.GetSelection().FirstOrDefault()?.GetText(-1); }
        catch { return null; }
    }

    /// <summary>Selects the first place a surface's document says <paramref name="words"/>, the keyboard given to it.</summary>
    private bool SelectWords(string automationId, string words) => Picked(automationId, words);

    /// <summary>
    /// Puts the caret just after the first place a surface's document says <paramref name="words"/>, words that end their line, as a reader
    /// does: a click past the end of the line they end. Read back from the surface, the caret has them just before it.
    /// </summary>
    private bool CaretAfter(string automationId, string words)
    {
        if (Surface(automationId) is not { } surface) return false;
        var seen = string.Empty;
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                surface.Focus();
                WaitForFs(() => FocusIsIn(automationId), 2);

                // The empty range at the words' end, picked out: where a screen reader puts the caret.
                if (surface.Patterns.Text.Pattern.DocumentRange.FindText(words, false, false) is not { } found) return false;
                found.MoveEndpointByRange(TextPatternRangeEndpoint.Start, found, TextPatternRangeEndpoint.End);
                found.Select();
                if (WaitForFs(() =>
                    {
                        if (surface.Patterns.Text.Pattern.GetSelection().FirstOrDefault() is not { } caret) return false;
                        var before = caret.Clone();
                        before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -words.Length);
                        seen = $"'{caret.GetText(-1)}' after '{before.GetText(-1)}'";
                        return caret.GetText(-1).Length == 0 && before.GetText(-1) == words;
                    }, 1)) return true;
            }
        }
        catch (Exception ex) { seen = $"threw {ex.GetType().Name}: {ex.Message}"; }

        Console.WriteLine($"CaretAfter gave up: {seen}");
        return false;
    }

    /// <summary>Clicks the middle of the first place a surface's document says <paramref name="words"/>, as a reader presses a link.</summary>
    private bool ClickOnWords(string automationId, string words) => OnWords(automationId, words, (_, range) =>
    {
        if (range.GetBoundingRectangles() is not [var box, ..]) return false;
        Mouse.Click(new System.Drawing.Point(box.X + box.Width / 2, box.Y + box.Height / 2));
        return true;
    });

    private bool OnWords(string automationId, string words, Func<AutomationElement, FlaUI.Core.ITextRange, bool> act)
    {
        if (Surface(automationId) is not { } surface) return false;
        try
        {
            if (surface.Patterns.Text.Pattern.DocumentRange.FindText(words, false, false) is not { } range) return false;
            var done = act(surface, range);
            Wait.UntilInputIsProcessed();
            return done;
        }
        catch { return false; }
    }

    /// <summary>
    /// Gives a surface the keyboard, then selects the first place its document says <paramref name="words"/>, until the surface says that is
    /// what is picked out. The place is found once the keyboard is there, since a surface taking the keyboard settles its caret, and what it
    /// is asked to pick before then does not hold; and found and picked again only after the surface has had a moment to say so.
    /// </summary>
    private bool Picked(string automationId, string words)
    {
        if (Surface(automationId) is not { } surface) return false;
        var seen = string.Empty;
        try
        {
            surface.Focus();
            if (!WaitForFs(() => FocusIsIn(automationId), 3))
            {
                Console.WriteLine($"Picked gave up: the keyboard went to {FocusedId()}, not {automationId}");
                return false;
            }

            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (surface.Patterns.Text.Pattern.DocumentRange.FindText(words, false, false) is not { } range) return false;
                range.Select();
                if (WaitForFs(() => (seen = surface.Patterns.Text.Pattern.GetSelection().FirstOrDefault()?.GetText(-1) ?? string.Empty) == words, 1))
                    return true;
            }
        }
        catch (Exception ex) { seen = $"threw {ex.GetType().Name}: {ex.Message}"; }

        Console.WriteLine($"Picked gave up: reading '{seen}'");
        return false;
    }

    /// <summary>Types <paramref name="text"/>, and waits as a person does before the next key.</summary>
    private static bool Typed(string text)
    {
        Keyboard.Type(text);
        Wait.UntilInputIsProcessed();
        Thread.Sleep(250);
        return true;
    }

    /// <summary>Presses <paramref name="key"/>, and waits as a person does before the next.</summary>
    private static void Pressed(VirtualKeyShort key)
    {
        PressKey(key);
        Wait.UntilInputIsProcessed();
        Thread.Sleep(250);
    }

    /// <summary>Slides the view-mode slider to a stop: Rendered (0), Split (1), Source (2). A range is driven by its value.</summary>
    private bool SetViewMode(double stop)
    {
        if (WaitForId("Writing_ViewMode", 5) is not { } slider) return false;
        try { slider.Patterns.RangeValue.Pattern.SetValue(stop); return true; }
        catch { return false; }
    }

    // ── The tab strip and the picker ─────────────────────────────────────────────

    private string? FrontTabName() =>
        Tabs().FirstOrDefault(tab => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)?.Name;

    private bool PickSaveType(string name)
    {
        if (FindInAppWindows("FileBrowser_SaveType")?.AsComboBox() is not { } choice) return false;
        try
        {
            choice.Select(name);
            choice.Collapse();
        }
        catch { return false; }
        return WaitForFs(() => choice.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name == name), 3);
    }

    private bool NameTheFile(string stem)
    {
        if (FindInAppWindows("FileBrowser_Name")?.AsTextBox() is not { } box) return false;
        box.Text = stem;
        return WaitForFs(() => box.Text == stem && FindInAppWindows("FileBrowser_Ok")?.IsEnabled == true, 3);
    }

    // ── Files and the clipboard ──────────────────────────────────────────────────

    /// <summary>Paragraphs to stand between the parts of a document, each saying which part it fills.</summary>
    private static string Filler(string part, int paragraphs) =>
        string.Concat(Enumerable.Range(1, paragraphs).Select(i => $"Filler paragraph {i} of {part}.\n\n"));

    /// <summary>A file's text, read while the app may still hold it open.</summary>
    private static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>
    /// Writes a file as another program does while the app has it open, trying again for a few seconds where the app has it open in a way
    /// that refuses the write; where it never stops refusing, what refused it is written out.
    /// </summary>
    private static bool WrittenElsewhere(string path, string text)
    {
        var refused = string.Empty;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try { File.WriteAllText(path, text); return true; }
            catch (IOException ex) { refused = ex.Message; Thread.Sleep(250); }
        }

        Console.WriteLine($"WrittenElsewhere gave up: {refused}");
        return false;
    }

    /// <summary>HTML on the clipboard as a browser puts it there — marked up, with its words beside it.</summary>
    private static void PutHtmlOnTheClipboard(string fragment, string words) => OnClipboardThread(() =>
    {
        var data = new DataObject();
        data.SetData(DataFormats.Html, ClipboardHtmlOf(fragment));
        data.SetData(DataFormats.UnicodeText, words);
        Clipboard.SetDataObject(data, true);
    });

    /// <summary>The marked-up text on the clipboard, or null where it holds none.</summary>
    private static string? ClipboardHtml()
    {
        string? html = null;
        OnClipboardThread(() => html = Clipboard.ContainsData(DataFormats.Html) ? Clipboard.GetData(DataFormats.Html) as string : null);
        return html;
    }

    private static void ClearClipboard() => OnClipboardThread(Clipboard.Clear);

    private static void OnClipboardThread(Action act)
    {
        var thread = new Thread(() => act());
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    /// <summary>
    /// <paramref name="fragment"/> in the clipboard's HTML format: a header giving the byte offsets of the document and of the fragment
    /// inside it. The fragment is ASCII, so its characters are its bytes.
    /// </summary>
    private static string ClipboardHtmlOf(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html><body><!--StartFragment-->";
        const string after  = "<!--EndFragment--></body></html>";

        var startHtml     = string.Format(header, 0, 0, 0, 0).Length;
        var startFragment = startHtml + before.Length;
        var endFragment   = startFragment + fragment.Length;
        var endHtml       = endFragment + after.Length;
        return string.Format(header, startHtml, endHtml, startFragment, endFragment) + before + fragment + after;
    }
}
