using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Audio.UI;

/// <summary>
/// One-pass UI journey for the Audio player: a draft recording's strip; a track opened via the explicit <b>"ShowAudioAction"</b>
/// ActionStrip button (not a default-mapping double-click), its drawers, tag editor, waveform and transport; the sample folder
/// queued by <b>"Play Folder"</b>, with its playlist and the queue's own controls; and background play, whose remote the chrome
/// holds while the player's tab is left — soft-asserting each so a single gap doesn't hide the rest.
///
/// The sandbox may have no audio output device, so nothing here depends on sound actually playing: what is checked is what the
/// player shows and offers either way.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("audio")]
public class AudioJourneyTests : UiJourneyTestBase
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
    public void Audio_Journey()
    {
        RunStep("a draft recording says it is not saved, and offers its Save as", DraftStrip);
        RunStep("the player's drawers, tag editor, waveform and transport", PlayerControls);
        RunStep("a folder played as a queue, with its playlist, then in the background", FolderQueue);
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
        var file = Path.GetFileName(Sample);
        var view = OpenFileVia(TestSampleData.Path("audio"), file, "ShowAudioAction", "AudioView");
        Assert.IsNotNull(view, "AudioView did not open via the 'As Audio' action.");

        // Side drawer toggles (Lyrics then back to Tags so the tag-editor buttons are visible).
        CheckInvoke("Lyrics toggle", "Audio_LyricsToggle");
        Check("Lyrics panel shows", () => WaitForId("Audio_Lyrics", 4) is not null || WaitForId("Audio_LyricsEmpty", 4) is not null);
        CheckInvoke("Tags toggle", "Audio_TagsToggle");

        // Tag editor (Tags panel).
        CheckPresent("Tag: change art", "Audio_TagChangeArt");
        CheckInvoke("Tag: remove art", "Audio_TagRemoveArt");
        CheckPresent("Tag: save", "Audio_TagSave");

        // The waveform is the seek bar, and UI Automation sees it as one: a slider whose value is the playhead. Setting it seeks —
        // loading the track to do so — and leaves the player standing.
        CheckPresent("Position readout", "Audio_Position");
        Check("The waveform is a seek bar UI Automation can set", () =>
        {
            if (WaitForId("Audio_Waveform", 5)?.Patterns.RangeValue.PatternOrDefault is not { } seekBar) return false;
            seekBar.SetValue(0.5);
            return seekBar.Maximum.Value == 1 && WaitForId("AudioView", 3) is not null;
        });

        // Transport — always present for a single track.
        CheckPresent("Volume slider", "Audio_Volume");
        CheckInvoke("Play / Pause", "Audio_PlayPause");
        CheckInvoke("Stop", "Audio_Stop");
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
