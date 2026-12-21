using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Features.UI;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the Audio player: a draft recording's strip; a track opened via the explicit <b>"ShowAudioAction"</b>
/// ActionStrip button (not a default-mapping double-click), its drawers, tag editor, waveform and transport; the sample folder
/// queued by <b>"Play Folder"</b>, with its playlist and the queue's own controls; and background play, whose remote the chrome
/// holds while the player's tab is left, playing on to the next track when one ends; and a player opened after Options sets its volume and
/// background play, starting as it says, and a queue played once Options turns playing on off, staying on the track that ended —
/// soft-asserting each so a single gap doesn't hide the rest.
///
/// What each step does is checked, not only that it is offered: a track opens titled for its file; setting the waveform seeks it and Stop
/// takes it back to the start; a title typed in the tag editor and saved is written into the file and read back from it; Play Folder
/// queues every track. The sandbox may have no audio output device, so nothing here depends on sound actually playing.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("audio")]
public class AudioJourneyTests : OptionsOverlayJourney
{
    private static readonly string Sample = TestSampleData.Files("audio").First();

    private readonly string _draft = Drafted(Sample);

    // The app opens into a recording made for the user and not saved yet, so its draft strip is the first thing there is to
    // check; the player's own controls follow, on a track opened from the file browser.
    protected override string? LaunchTabKind => "Audio";

    protected override IReadOnlyDictionary<string, string> LaunchTabParams => new Dictionary<string, string>
    {
        ["paths"] = _draft,
        ["draft"] = Path.GetDirectoryName(Sample)!,
    };

    /// <summary>A recording not yet saved, the player on a saved track, a folder's queue, and playing in the background.</summary>
    [TestMethod]
    [CoversNode("audio-ui")]
    [CoversNode("made-file-drafts")]
    [JourneyCovers("node:audio-open")]
    [JourneyCovers("node:audio-engine")]
    [JourneyCovers("node:audio-tag-io")]
    [JourneyCovers("config:AudioConfig.Volume")]
    [JourneyCovers("config:AudioConfig.BackgroundPlay")]
    [JourneyCovers("config:AudioConfig.AutoAdvance")]
    [JourneyCovers("node:audio-autoadvance")]
    public void A_track_is_opened_sought_retagged_and_a_folder_queued_and_played_in_the_background()
    {
        RunStep("a draft recording says it is not saved, and offers its Save as", DraftStrip);
        RunStep("the player's drawers, tag editor, waveform and transport", PlayerControls);
        RunStep("a folder played as a queue, with its playlist, then in the background", FolderQueue);
        RunStep("a player opens at the volume Options sets, playing on in the background where it says so", WhatOptionsSaysAPlayerStartsWith);
        AssertJourney();
    }

    /// <summary>The strip over a draft says so, and carries the Save as that keeps it — the player has no Save of its own.</summary>
    private void DraftStrip()
    {
        CheckPresent("The draft says it is not saved", "Draft_Banner", 15);
        CheckPresent("Its Save as", "Draft_SaveAs");
    }

    /// <summary>
    /// A copy of <paramref name="sample"/> in a temp folder of its own, as a draft is kept — under a name of its own, because the
    /// draft's tab is titled with it and the journey finds the sample's row in the file browser by name.
    /// </summary>
    private static string Drafted(string sample)
    {
        var folder = TestTemp.CreateSubdirectory("nexaflow-audio-draft-journey-").FullName;
        var draft = Path.Combine(folder, "unsaved-" + Path.GetFileName(sample));
        File.Copy(sample, draft);
        return draft;
    }

    private void PlayerControls()
    {
        // A copy, in a folder of the journey's own, since the tag editor writes into the file.
        var folder = TestTemp.CreateSubdirectory("ux-audio-").FullName;
        var file = Path.GetFileName(Sample);
        var track = Path.Combine(folder, file);
        File.Copy(Sample, track);

        var view = OpenFileVia(folder, file, "ShowAudioAction", "AudioView");
        Assert.IsNotNull(view, "AudioView did not open via the 'As Audio' action.");
        Check("A track with no tags is titled for its file", () =>
            WaitForName(Path.GetFileNameWithoutExtension(file), 5) is not null || WaitForName(file, 1) is not null);

        // Side drawer toggles (Lyrics then back to Tags so the tag-editor buttons are visible).
        CheckInvoke("Lyrics toggle", "Audio_LyricsToggle");
        Check("Lyrics panel shows", () => WaitForId("Audio_Lyrics", 4) is not null || WaitForId("Audio_LyricsEmpty", 4) is not null);
        CheckInvoke("Tags toggle", "Audio_TagsToggle");
        CheckPresent("Tag: change art", "Audio_TagChangeArt");
        Check("Save waits for an edit", () => WaitForId("Audio_TagSave", 3) is { IsEnabled: false });
        CheckDoes("Removing the art is an edit: Save is offered", "Audio_TagRemoveArt", () =>
            WaitForFs(() => WaitForId("Audio_TagSave", 1) is { IsEnabled: true }, 3));

        // ── Tags written into the file ────────────────────────────────────────
        const string title = "Journey tone";
        Check("A title is typed in the tag editor", () => TypeInto("Audio_TagTitle", title));
        CheckDoes("Save writes it into the file", "Audio_TagSave", () =>
            WaitForFs(() => FileHolds(track, title), 10));
        Check("Read back from the file, the track is titled by it and nothing is left to save", () =>
            WaitForName(title, 5) is not null && WaitForId("Audio_TagSave", 3) is { IsEnabled: false });

        // ── The waveform seeks, and Stop goes back to the start ───────────────
        CheckPresent("Position readout", "Audio_Position");
        Check("Setting the waveform seeks halfway", () =>
        {
            if (WaitForId("Audio_Waveform", 5)?.Patterns.RangeValue.PatternOrDefault is not { } seekBar) return false;
            seekBar.SetValue(0.5);
            return WaitForFs(() => Math.Abs(seekBar.Value.Value - 0.5) < 0.05, 5);
        });
        CheckPresent("Volume slider", "Audio_Volume");
        CheckInvoke("Play / Pause", "Audio_PlayPause");
        CheckDoes("Stop takes the playhead back to the start", "Audio_Stop", () =>
            WaitForFs(() => WaitForId("Audio_Waveform", 1)?.Patterns.RangeValue.PatternOrDefault is { } seekBar && seekBar.Value.Value == 0, 5));
    }

    /// <summary>Whether the file's bytes hold <paramref name="text"/>, as a tag writes it: in single bytes or as UTF-16.</summary>
    private static bool FileHolds(string path, string text)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (IOException) { return false; }
        return Contains(bytes, System.Text.Encoding.ASCII.GetBytes(text)) || Contains(bytes, System.Text.Encoding.Unicode.GetBytes(text));

        static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;
    }
    /// <summary>
    /// The samples' folder queued whole by Play Folder: the counter says where in it the player stands, the playlist lists it, and the
    /// queue's skip buttons show. It starts playing, and a track this short may already have rolled on, so where it stands is read
    /// rather than assumed. Then the queue is left playing in the background.
    /// </summary>
    private void FolderQueue()
    {
        var folder = TestSampleData.Path("audio");
        var view = OpenFileVia(Path.GetDirectoryName(folder)!, Path.GetFileName(folder), "AudioFolderAction", "Audio_QueuePosition");
        Assert.IsNotNull(view, "Play Folder did not open the samples' folder as a queue.");

        var count = TestSampleData.Files("audio").Count;
        Check("The counter says where in the queue it stands", () =>
            WaitForId("Audio_QueuePosition", 5)?.Name is { } text && text.EndsWith($" / {count}", StringComparison.Ordinal));
        Check("When a track ends, the next one plays: the counter moves on", () => WaitForFs(() => QueueOn(2), 10));
        CheckDoes("Playlist toggle opens the queue", "Audio_PlaylistToggle", () => WaitForId("Audio_Playlist", 4) is not null);
        Check("The playlist lists every track", () =>
            WaitForId("Audio_Playlist", 4)?.FindAllChildren().Length == count);
        CheckPresent("Previous track", "Audio_Previous");
        CheckPresent("Next track", "Audio_Next");

        // In the same step: the file browser it was opened from is this step's tab, closed with it when the step ends.
        BackgroundPlay();
    }

    /// <summary>
    /// Background on, then away to the file browser: the player keeps going and the chrome holds its remote, whose play/pause drives
    /// the same player. Back on the player's tab — titled for the folder it plays, among the journey's several audio tabs — the remote
    /// goes. Background is switched off again, as the journey found it.
    /// </summary>
    private void BackgroundPlay()
    {
        var folder = Path.GetFileName(TestSampleData.Path("audio"));
        CheckInvoke("Background toggle", "Audio_BackgroundToggle");
        Check("Leaving for the file browser", () => SelectTab("TabItem_FileSystem"));
        CheckPresent("The chrome holds the player's remote", "Audio_Chrome_PlayPause", 6);
        CheckInvoke("The remote's play / pause", "Audio_Chrome_PlayPause");
        CheckPresent("The remote's next track", "Audio_Chrome_Next");

        Check("Back on the player", () => SelectTab("TabItem_Audio", titled: folder));
        Check("Its remote leaves the chrome", () => WaitForFs(() => !Exists("Audio_Chrome_PlayPause"), 5));
        CheckInvoke("Background off again", "Audio_BackgroundToggle");
    }

    /// <summary>What a player starts with is what Options says: its volume, and whether it plays on when its tab is left.</summary>
    private void WhatOptionsSaysAPlayerStartsWith()
    {
        var list = OpenOptions("AudioView");
        SelectSection(list, "Audio Player", "cfg_Volume");
        Check("Volume: 0.3", () => EnterSetting("cfg_Volume", "0.3"));
        Check("Keep playing when you leave the tab switches on", () => SwitchBeside("Keep playing when you leave the tab", true));
        Check("Play the next track when one ends switches off", () => SwitchBeside("Play the next track when one ends", false));
        Check("Save keeps them and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();

        var folder = TestTemp.CreateSubdirectory("ux-audio-options-").FullName;
        var file   = Path.GetFileName(Sample);
        File.Copy(Sample, Path.Combine(folder, file));
        Assert.IsNotNull(OpenFileVia(folder, file, "ShowAudioAction", "AudioView"), "AudioView did not open via the 'As Audio' action.");

        Check("the player opens at that volume", () =>
            WaitForFs(() => WaitForId("Audio_Volume", 1)?.Patterns.RangeValue.PatternOrDefault?.Value.Value is double volume
                            && System.Math.Abs(volume - 0.3) < 0.001, 5));
        Check("playing on in the background", () =>
            WaitForId("Audio_BackgroundToggle", 5)?.Patterns.Toggle.PatternOrDefault?.ToggleState.Value == ToggleState.On);
        CheckInvoke("Background off again, as it comes", "Audio_BackgroundToggle");

        // The samples' tracks last under a second, so a queue still on its first well after it began has stopped where that one ended.
        var samples = TestSampleData.Path("audio");
        // The row picked out of the file list: the folder tree, opened onto the samples by now, names the folder too.
        Check("Play Folder queues the samples again", () =>
        {
            NavigateFileBrowserTo(Path.GetDirectoryName(samples)!);
            if (FindInFileList(Path.GetFileName(samples), 8) is not { } row) return false;
            row.Click();
            Wait.UntilInputIsProcessed();
            if (WaitForId("AudioFolderAction", 6) is not { } play) return false;
            play.AsButton().Invoke();
            return WaitForId("Audio_QueuePosition", 15) is not null;
        });
        Check("with playing on switched off, the queue stays on the track that ended", () => !WaitForFs(() => QueueOn(2), 4) && QueueOn(1));
    }

    /// <summary>Whether the queue's counter says it stands on its <paramref name="track"/>th track.</summary>
    private bool QueueOn(int track) =>
        WaitForId("Audio_QueuePosition", 1)?.Name is { } text && text.StartsWith($"{track} / ", StringComparison.Ordinal);

    /// <summary>Brings a tab whose AutomationId is <paramref name="tabId"/> to the front — the one <paramref name="titled"/> names, or
    /// else the newest — by clicking it, as a person does: selecting its item through UI Automation does not make it the shown tab.</summary>
    private bool SelectTab(string tabId, string? titled = null)
    {
        var tabs = MainWindow.FindAllDescendants(cf => cf.ByAutomationId(tabId));
        var tab = titled is null
            ? tabs.LastOrDefault()
            : tabs.FirstOrDefault(each => each.FindFirstDescendant(cf => cf.ByName(titled)) is not null);
        if (tab is null) return false;
        tab.Click();
        return true;
    }
}

