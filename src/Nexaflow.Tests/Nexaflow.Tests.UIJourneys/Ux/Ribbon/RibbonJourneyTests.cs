using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Point = System.Drawing.Point;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The ribbon made one's own, from the shipped one. In its editor a draft is changed and dropped, then changed again and kept: a button
/// renamed, made compact, coloured and shaped, one dragged, one removed, a page added. On the bar, compact buttons share a column, and a
/// narrow window keeps the last buttons under •••. A button's own menu renames, colours, shapes, resizes and deletes it, and opens its
/// page in a window of its own. And a tab, a file's action, a link and a file, each dragged there, become buttons.
/// <para>
/// What a change comes to is read from the workspace's saved ribbon as well as off the bar: a button that only looked changed would be
/// back as it was at the next launch.
/// </para>
/// </summary>
[TestClass]
[CoversNode("ribbon")]
public class RibbonJourneyTests : OptionsOverlayJourney
{
    /// <summary>The cards of the shipped ribbon's buttons, numbered as they stand on it.</summary>
    private const string ThisPcCard = "RibbonEditor_Card2", AiChatCard = "RibbonEditor_Card3", ScratchpadCard = "RibbonEditor_Card4",
                         SolverCard = "RibbonEditor_Card5", ProcessesCard = "RibbonEditor_Card7";

    private string _folder = null!;

    protected override void OnUISetup()
    {
        _folder = TestTemp.CreateSubdirectory("pinned-").FullName;
        foreach (var name in new[] { "one.txt", "two.txt" }) File.WriteAllText(Path.Combine(_folder, name), name);
    }

    [TestMethod]
    [JourneyCovers("node:ribbon-editor")]
    [JourneyCovers("node:ribbon-bar")]
    [JourneyCovers("node:ribbon-quickedit-group")]
    [JourneyCovers("node:ribbon-pin-group")]
    public void A_ribbon_is_edited_narrowed_changed_from_its_buttons_and_pinned_to()
    {
        Assert.IsNotNull(WaitForId("DirectoryTree", 15), "The file browser the app launches into did not load.");
        RunStep("the editor: a draft dropped, a draft kept, and the shipped ribbon back", TheEditor);
        RunStep("the bar: what does not fit under •••, and compact buttons stacked", TheBar);
        RunStep("a button's own menu", AButtonsMenu);
        RunStep("a tab, a file's action, a link and a file dragged to the ribbon", WhatIsDraggedThere);
        AssertJourney();
    }

    // ── The editor ───────────────────────────────────────────────────────────

    private void TheEditor()
    {
        Check("The editor opens on a card for each thing on the ribbon", () => EditorOpens() && WaitForFs(() => Cards().Count == 13, 3));
        Check("A button is renamed in the draft", () => Chosen(SolverCard) && TypeInto("RibbonEditor_Name", "Sums"));
        Check("and the ribbon is as it was", () => Exists("Ribbon_Solver") && !Exists("Ribbon_Sums"));
        CheckDoes("Cancel drops the draft", "RibbonEditor_Cancel",
                  () => WaitForGone("Chrome_RibbonEditor") && Exists("Ribbon_Solver") && !Exists("Ribbon_Sums") && Saved("Sums") is null);

        Check("Opened again, it starts from the ribbon as it stands", () => EditorOpens() && WaitForFs(() => Cards().Count == 13, 3));
        Check("The button is renamed again", () => Chosen(SolverCard) && TypeInto("RibbonEditor_Name", "Sums"));
        CheckInvoke("and made compact", "RibbonEditor_SizeToggle");
        Check("Its background is coloured", () =>
            Chosen("RibbonEditor_SectionColours") && Chosen("RibbonEditor_SlotBackground") && PressNth("RibbonEditor_Colour_SwatchTeal", 0));
        Check("and how well its words read on it is said", () => WaitForFs(() => Says("Contrast "), 3));
        Check("Reset look takes the colour off again", () => PressNth("RibbonEditor_ResetLook", 0) && Chosen("RibbonEditor_SectionShape")
            && WaitForId("RibbonEditor_ShapeStandard", 3)?.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true);
        Check("It is shaped a pill", () => Chosen("RibbonEditor_ShapePill"));
        Check("and coloured after all", () =>
            Chosen("RibbonEditor_SectionColours") && Chosen("RibbonEditor_SlotBackground") && PressNth("RibbonEditor_Colour_SwatchTeal", 0));

        Check("A card dragged before another moves there", () =>
        {
            if (WaitForId(ScratchpadCard, 3) is not { } dragged || WaitForId(ThisPcCard, 3) is not { } before) return false;
            var at = before.BoundingRectangle;
            OutsideDrag.Press(CentreOf(dragged), new Point(at.Left + 4, at.Top + at.Height / 2));
            return WaitForFs(() => Place(ScratchpadCard) == Place(ThisPcCard) - 1, 3);
        });
        Check("The arrow moves the chosen one place", () =>
        {
            var place = Place(ProcessesCard);
            return Chosen(ProcessesCard) && PressNth("RibbonEditor_MoveLeft", 0) && WaitForFs(() => Place(ProcessesCard) == place - 1, 3);
        });
        Check("A button is removed", () => Chosen(AiChatCard) && PressNth("RibbonEditor_DeleteItem", 0) && WaitForFs(() => Place(AiChatCard) < 0, 3));
        Check("A separator is added", () =>
        {
            var separators = Separators();
            return PressNth("RibbonEditor_AddSeparator", 0) && WaitForFs(() => Separators() == separators + 1, 3);
        });
        Check("A page the ribbon has no button for is added", () =>
        {
            var cards = Cards().Count;
            return ChooseSetting("RibbonEditor_PageCatalog", "Desktop") && PressNth("RibbonEditor_AddPage", 0) && WaitForFs(() => Cards().Count == cards + 1, 3);
        });
        CheckDoes("Done puts the draft on the ribbon", "RibbonEditor_Done", () =>
            WaitForGone("Chrome_RibbonEditor") && WaitForFs(() => Exists("Ribbon_Sums") && !Exists("Ribbon_Solver") && !Exists("Ribbon_AI Chat"), 5));
        Check("and keeps it: the name, the size, the shape and the colour", () => WaitForFs(() =>
            Saved("Sums") is { } sums && Is(sums, "IsHalf", "true") && Is(sums, "Shape", "Pill") && Text(sums, "Background").Contains("Teal"), 5));
        Check("in the order it was given", () => SavedPlace("Scratchpad") is >= 0 and var at && at == SavedPlace("This PC") - 1);
        CheckDoes("The renamed button opens the page it did", "Ribbon_Sums", () => WaitForId("TabItem_Solver", 10) is not null);
        var tabs = Tabs().Count;
        CheckDoes("The added one opens its page", "Ribbon_Desktop", () => WaitForFs(() => Tabs().Count == tabs + 1, 10));

        Check("Reset to defaults changes the draft alone", () =>
            EditorOpens() && PressNth("RibbonEditor_ResetDefaults", 0) && WaitForFs(() => Cards().Count == 13, 3) && Exists("Ribbon_Sums"));
        CheckDoes("until Done brings the shipped ribbon back", "RibbonEditor_Done", () =>
            WaitForGone("Chrome_RibbonEditor") && WaitForFs(() => Exists("Ribbon_Solver") && Exists("Ribbon_AI Chat") && !Exists("Ribbon_Sums"), 5));
    }

    private bool EditorOpens() => PressNth("Chrome_RibbonEdit", 0) && WaitForId("Chrome_RibbonEditor", 5) is not null;

    /// <summary>The ids of the editor's cards, in the draft's order.</summary>
    private List<string> Cards() =>
        WaitForId("RibbonEditor_Strip", 1)?.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .Select(card => card.Properties.AutomationId.ValueOrDefault ?? "").ToList() ?? [];

    private int Place(string card) => Cards().IndexOf(card);

    private int Separators() => Cards().Count(card => card.StartsWith("RibbonEditor_Separator", StringComparison.Ordinal));

    /// <summary>Chooses the list item of this id: a card, a section, a colour's slot, a shape.</summary>
    private bool Chosen(string id)
    {
        if (WaitForId(id, 5)?.Patterns.SelectionItem.PatternOrDefault is not { } item) return false;
        item.Select();
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => item.IsSelected.ValueOrDefault, 2);
    }

    // ── A button's own menu ──────────────────────────────────────────────────

    private void AButtonsMenu()
    {
        Check("Rename asks for the name, and the button takes it", () =>
            FromMenuOf("Documents", "Rename") && WaitForId("ShellPromptBox", 5) is { } name && SetText(name, "Papers") && PressNth("ShellPromptOk", 0)
            && WaitForFs(() => Exists("Ribbon_Papers") && !Exists("Ribbon_Documents") && Saved("Papers") is not null, 5));
        Check("Recolour ▸ Background colours it from the picker", () =>
            FromMenuOf("Papers", "Recolour", "Background") && Picked("RibbonQuick_Colour_SwatchTeal")
            && WaitForFs(() => Saved("Papers") is { } papers && Text(papers, "Background").Contains("Teal"), 5));
        Check("Recolour ▸ Border brings an outline with its colour", () =>
            FromMenuOf("Papers", "Recolour", "Border") && Picked("RibbonQuick_Colour_SwatchTeal")
            && WaitForFs(() => Saved("Papers") is { } papers && Text(papers, "BorderColor").Contains("Teal") && Is(papers, "BorderWeight", "Thin"), 5));
        Check("Shape ▸ Circle shapes it", () =>
            FromMenuOf("Papers", "Shape", "Circle") && WaitForFs(() => Saved("Papers") is { } papers && Is(papers, "Shape", "Circle"), 5));
        Check("Change icon gives it the icon picked", () =>
            FromMenuOf("Papers", "Change icon") && WaitFor(() => FindInAppWindows("RibbonQuick_Icons_Search"), 5) is { } search && SetText(search, "home")
            && WaitFor(() => FindInAppWindows("RibbonQuick_Icons_Icon_FluentRegular_home"), 5) is { } home && Pressed(home)
            && WaitForFs(() => Saved("Papers") is { } papers && Text(papers, "Icon").Contains("home", StringComparison.OrdinalIgnoreCase), 5));
        Check("Shrink makes it compact", () => FromMenuOf("Papers", "Shrink") && WaitForFs(() => Saved("Papers") is { } papers && Is(papers, "IsHalf", "true"), 5));
        Check("and Grow full size again", () => FromMenuOf("Papers", "Grow") && WaitForFs(() => Saved("Papers") is { } papers && !Is(papers, "IsHalf", "true"), 5));

        AutomationElement? other = null;
        Check("Open in new Window opens its page in a window of its own", () =>
            FromMenuOf("Processes", "Open in new Window") && (other = WaitFor(() => OtherWindowHolding("TabItem_Processes"), 15)) is not null);
        Check("and this one has no such tab", () => !Exists("TabItem_Processes"));
        Check("That window closes", () =>
        {
            if (other is null) return false;
            other.AsWindow().Close();
            return WaitForFs(() => OtherWindowHolding("TabItem_Processes") is null, 5);
        });

        Check("Delete asks first, and Cancel keeps the button", () =>
            FromMenuOf("Pictures", "Delete") && WaitForId("Chrome_ConfirmCancel", 5) is not null && PressNth("Chrome_ConfirmCancel", 0)
            && WaitForGone("Chrome_ConfirmCancel") && Exists("Ribbon_Pictures"));
        Check("Confirmed, it is gone", () =>
            FromMenuOf("Pictures", "Delete") && WaitForId("Chrome_ConfirmOk", 5) is not null && PressNth("Chrome_ConfirmOk", 0)
            && WaitForFs(() => !Exists("Ribbon_Pictures") && Saved("Pictures") is null, 5));
    }

    /// <summary>Right-clicks the button of this label and picks from its menu, a submenu's item after the item it opens from.</summary>
    private bool FromMenuOf(string label, params string[] items)
    {
        if (WaitForId("Ribbon_" + label, 5) is not { } button) return false;
        RightClickAt(CentreOf(button));
        Wait.UntilInputIsProcessed();
        return items.All(PickMenuItem);
    }

    /// <summary>Presses what a button's flyout shows under this id, and puts the flyout away with Escape.</summary>
    private bool Picked(string id)
    {
        if (WaitFor(() => FindInAppWindows(id), 5) is not { } choice || !Pressed(choice)) return false;
        PressKey(VirtualKeyShort.ESCAPE);
        return WaitForFs(() => FindInAppWindows(id) is null, 3);
    }

    private AutomationElement? OtherWindowHolding(string id) =>
        App.GetAllTopLevelWindows(Automation)
           .Where(window => window.Properties.NativeWindowHandle.ValueOrDefault != MainWindow.Properties.NativeWindowHandle.ValueOrDefault)
           .FirstOrDefault(window => window.FindFirstDescendant(cf => cf.ByAutomationId(id)) is not null);

    // ── The bar ──────────────────────────────────────────────────────────────

    private void TheBar()
    {
        Check("The buttons stand left to right in the ribbon's order", () =>
        {
            var lefts = new[] { "Projects", "This PC", "AI Chat", "Scratchpad", "Solver", "Artist", "Processes", "Documents", "Pictures", "Videos", "Music" }
                .Select(label => WaitForId("Ribbon_" + label, 2)?.BoundingRectangle.Left ?? -1).ToList();
            return lefts.All(left => left >= 0) && lefts.Zip(lefts.Skip(1)).All(pair => pair.First < pair.Second);
        });


        var size = MainWindow.BoundingRectangle;
        Check("In a narrow window the last buttons go under •••", () => Resized(600, size.Height) && WaitForId("Chrome_RibbonOverflow", 5) is not null && !Exists("Ribbon_Music"));
        Check("where one still opens its page", () =>
        {
            var tabs = Tabs().Count;
            return PressNth("Chrome_RibbonOverflow", 0) && WaitFor(() => FindInAppWindows("RibbonOverflow_Music"), 5) is { } music && Pressed(music)
                && WaitForFs(() => Tabs().Count == tabs + 1 || Exists("Chrome_TabOverflow"), 10);
        });
        Check("and with room again they are back on the bar", () => Resized(size.Width, size.Height) && WaitForFs(() => Exists("Ribbon_Music") && !Exists("Chrome_RibbonOverflow"), 5));
        Check("Two compact buttons side by side share a column", () =>
            FromMenuOf("Videos", "Shrink") && FromMenuOf("Music", "Shrink")
            && WaitForFs(() => WaitForId("Ribbon_Videos", 1)?.BoundingRectangle is { } above && WaitForId("Ribbon_Music", 1)?.BoundingRectangle is { } below
                            && above.Left == below.Left && above.Bottom <= below.Top, 3));
    }

    private bool Resized(double width, double height)
    {
        if (MainWindow.Patterns.Transform.PatternOrDefault is not { } transform || !transform.CanResize.ValueOrDefault) return false;
        transform.Resize(width, height);
        Wait.UntilInputIsProcessed();
        return true;
    }

    // ── What is dragged there ────────────────────────────────────────────────

    private void WhatIsDraggedThere()
    {
        // The whole screen, so every button the drags make has room on the bar.
        CheckInvoke("Maximise", "Chrome_MaximizeRestore");
        NavigateFileBrowserTo(_folder);
        var folder = Path.GetFileName(_folder);

        Check("A tab dragged before the first button becomes one there", () =>
            FrontTab() is { } tab && WaitForId("Ribbon_Projects", 5)?.BoundingRectangle is { } first
            && Dragged(CentreOf(tab), new Point(first.Left + 6, first.Top + first.Height / 2)) && WaitForFs(() => SavedPlace(folder) == 0, 5));
        Check("opening the folder it showed", () => Saved(folder)?["PageParams"]?.ToJsonString().Contains(folder, StringComparison.Ordinal) == true);
        Check("Dragged there again it is refused: the ribbon has that button", () =>
        {
            var kept = SavedItems().Count;
            return FrontTab() is { } tab && Dragged(CentreOf(tab), RibbonsEnd()) && !WaitForFs(() => SavedItems().Count != kept, 2);
        });

        Check("A file's action dragged there becomes a button for that file", () =>
            SelectInFileList("one.txt", 10) && WaitForId("ShowTextAction", 5) is { } tile && Dragged(CentreOf(tile), RibbonsEnd())
            && WaitForFs(() => Saved("As Text: one.txt") is not null, 5));
        CheckDoes("which runs the action on it", "Ribbon_As Text: one.txt", () => WaitForId("TextView", 10) is not null);

        var from = new Point(MainWindow.BoundingRectangle.Left + MainWindow.BoundingRectangle.Width / 2, MainWindow.BoundingRectangle.Top + MainWindow.BoundingRectangle.Height / 2);
        Check("A link dragged from a browser becomes a button for its page", () =>
        {
            OutsideDrag.Link(from, RibbonsEnd(), "https://pinned.example.test/page");
            return WaitForFs(() => SavedItems().Any(item => item["PageParams"]?.ToJsonString().Contains("pinned.example.test", StringComparison.Ordinal) == true), 5);
        });
        Check("A file dragged from another application becomes a shortcut to it", () =>
        {
            OutsideDrag.Files(from, RibbonsEnd(), Path.Combine(_folder, "two.txt"));
            return WaitForFs(() => Saved("two.txt") is not null, 5);
        });
    }

    private AutomationElement? FrontTab() => Tabs().FirstOrDefault(tab => tab.AutomationId == FrontTabId());

    private static bool Dragged(Point from, Point to)
    {
        OutsideDrag.Press(from, to);
        return true;
    }

    /// <summary>A point on the bar past its last button, where what is dropped goes last.</summary>
    private Point RibbonsEnd()
    {
        var bar = WaitForId("RibbonBarControl", 5)!.BoundingRectangle;
        return new Point(bar.Left + (int)(bar.Width * 0.94), bar.Top + bar.Height / 2);
    }

    // ── The saved ribbon ─────────────────────────────────────────────────────

    /// <summary>What the workspace's saved ribbon holds, in order; nothing while it has not been saved, or is being.</summary>
    private List<JsonObject> SavedItems()
    {
        try
        {
            var saved = Path.Combine(ConfigDir, "Contexts", "Default", "ribbon.json");
            return File.Exists(saved) && JsonNode.Parse(File.ReadAllText(saved))?["Items"] is JsonArray items ? items.OfType<JsonObject>().ToList() : [];
        }
        catch (IOException) { return []; }     // mid-write: read again
        catch (JsonException) { return []; }
    }

    private JsonObject? Saved(string label) => SavedItems().FirstOrDefault(item => Text(item, "Label") == label);

    private int SavedPlace(string label) => SavedItems().FindIndex(item => Text(item, "Label") == label);

    private static string Text(JsonObject item, string field) => item[field]?.ToString() ?? "";

    private static bool Is(JsonObject item, string field, string value) => string.Equals(Text(item, field), value, StringComparison.OrdinalIgnoreCase);

    // ── Helpers ──────────────────────────────────────────────────────────────

    private bool Says(string words) =>
        MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(text => text.Name?.StartsWith(words, StringComparison.Ordinal) == true);

    private static bool Pressed(AutomationElement element)
    {
        element.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    private static bool SetText(AutomationElement box, string text)
    {
        box.AsTextBox().Text = text;
        Wait.UntilInputIsProcessed();
        return true;
    }
}
