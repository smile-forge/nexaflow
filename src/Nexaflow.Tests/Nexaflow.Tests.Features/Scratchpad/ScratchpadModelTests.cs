using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Scratchpad;
using Nexaflow.Features.Scratchpad.Models;
using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Features.Scratchpad.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using NSubstitute;
using SkiaSharp;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Scratchpad;

/// <summary>
/// What the board decides without a view: what a drop or a paste becomes, on the board or in a note; how big a picture's note starts; what
/// the AI tools read of a note; and a note kept in the old flow-document form read once as its words.
/// </summary>
[TestClass]
public class ScratchpadModelTests
{
    private string _root = string.Empty;
    private PostItStore _store = null!;

    [TestInitialize]
    public void Setup()
    {
        _root  = TestTemp.CreateSubdirectory($"scratchpadmodel_{Guid.NewGuid():N}").FullName;
        _store = new PostItStore(Path.Combine(_root, "board"));
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private ScratchpadViewModel Board() => new(new ScratchpadConfig(), _store, Substitute.For<IShellServices>(), VirtualFileSystem.Instance);

    private string Picture(string name, int width, int height)
    {
        var path = Path.Combine(_root, name);
        using var bitmap = new SKBitmap(width, height);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }

    private string Ordinary(string name, string text = "x")
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return path;
    }

    // ── A drop or a paste on the board ───────────────────────────────────────

    [TestMethod]
    [CoversNode("universal-drop-target")]
    public void FilesDroppedOnTheBoard_BecomeAPictureNoteAndALinkNote_Cascaded()
    {
        using var board = Board();
        var picture = Picture("photo.png", 40, 30);
        var report  = Ordinary("report.pdf");

        var added = board.AddFromPayload(new DragPayload((DragKinds.Files, new[] { picture, report })), new BoardPoint(300, 300));

        Assert.AreEqual(2, added.Count);
        StringAssert.StartsWith(added[0].Content, "![](");
        StringAssert.Contains(added[1].Content, "report.pdf");
        Assert.AreEqual(added[0].X + 24, added[1].X, "a second file lands a step down and right, not on the first");
        Assert.AreEqual(added[0].Y + 24, added[1].Y);
    }

    [TestMethod]
    [CoversNode("note-text")]
    public void WordsDroppedOnTheBoard_BecomeATextNote_WhereTheyWereLetGo()
    {
        using var board = Board();

        var added = board.AddFromPayload(new DragPayload((DragKinds.Text, "buy milk")), new BoardPoint(500, 400));

        Assert.AreEqual("buy milk", added.Single().Content);
        Assert.AreEqual(400, added[0].X, "centred on the point: a note is 200 across");
        Assert.AreEqual(300, added[0].Y);
    }

    [TestMethod]
    [CoversNode("note-url-preview")]
    public void AWebAddressDroppedOnTheBoard_BecomesALinkNote()
    {
        using var board = Board();

        var added = board.AddFromPayload(new DragPayload((DragKinds.Link, "https://example.com/page")), new BoardPoint(0, 0));

        Assert.AreEqual("https://example.com/page", added.Single().Content);
    }

    [TestMethod]
    [CoversNode("universal-drop-target")]
    public void APayloadCarryingNothingANoteKeeps_AddsNothing()
    {
        using var board = Board();

        var added = board.AddFromPayload(new DragPayload(), new BoardPoint(0, 0));

        Assert.AreEqual(0, added.Count);
        Assert.AreEqual(0, board.Notes.Count);
    }

    // ── A drop or a paste on a note ──────────────────────────────────────────

    [TestMethod]
    [CoversNode("postit-content-types")]
    public void APictureDroppedOnANote_IsKeptInItsFolder_AndEmbedded()
    {
        using var board = Board();
        var note = board.AddNoteWithContent("hello", new BoardPoint(0, 0));
        var picture = Picture("shot.png", 10, 10);

        var markdown = note.MarkdownFor(new DragPayload((DragKinds.Files, new[] { picture })));

        StringAssert.StartsWith(markdown, "![](");
        Assert.AreEqual(1, Directory.GetFiles(note.AttachmentDirectory!).Length, "the picture follows the note, not the folder it came from");
    }

    [TestMethod]
    [CoversNode("note-url-preview")]
    public void ALinkDroppedOnANote_IsWrittenAsItself_ThenItsPreviewIsWrittenOverIt()
    {
        var note = new PostItViewModel(new PostItNote { Content = "see " });
        Action<string>? ready = null;
        note.RequestUrlPreview = (_, onReady) => ready = onReady;

        var markdown = note.MarkdownFor(new DragPayload((DragKinds.Link, "https://example.com")));
        Assert.AreEqual("https://example.com", markdown);

        note.Content = "see https://example.com and more";
        ready!("**Example**");

        Assert.AreEqual("see **Example** and more", note.Content, "the preview takes the link's place, wherever the reader has typed since");
    }

    [TestMethod]
    [CoversNode("note-text")]
    public void WordsPastedIntoANote_ArePastedAsWords()
    {
        var note = new PostItViewModel(new PostItNote());

        var pasted = note.PasteOf(new DragPayload((DragKinds.Text, "plain words")));

        Assert.IsNotNull(pasted);
        Assert.AreEqual("plain words", pasted.Words);
    }

    [TestMethod]
    [CoversNode("note-file-link")]
    public void AFilePastedIntoANote_IsPastedAsItsLink()
    {
        var note = new PostItViewModel(new PostItNote());
        var report = Ordinary("notes.txt");

        var pasted = note.PasteOf(new DragPayload((DragKinds.Files, new[] { report })));

        Assert.IsNotNull(pasted);
        Assert.AreEqual(string.Empty, pasted.Words);
        StringAssert.Contains(pasted.Markdown, new Uri(report).AbsoluteUri);
    }

    [TestMethod]
    [CoversNode("note-text")]
    public void APasteOfNothing_PastesNothing() =>
        Assert.IsNull(new PostItViewModel(new PostItNote()).PasteOf(new DragPayload()));

    // ── A picture's note ─────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("note-image")]
    public void ALargePicture_IsShownAtMost360Across_KeepingItsShape()
    {
        var (width, height) = PictureFootprint.For(1200, 600);

        Assert.AreEqual(360 + 16, width);
        Assert.AreEqual(180 + 44, height);
    }

    [TestMethod]
    [CoversNode("note-image")]
    public void ATinyPicture_StillGetsANoteThatCanBeHeld() =>
        Assert.AreEqual((140.0, 140.0), PictureFootprint.For(8, 8));

    [TestMethod]
    [CoversNode("note-image")]
    public void ADroppedPictureNote_IsSizedFromThePicturesHeader()
    {
        using var board = Board();
        var picture = Picture("wide.png", 720, 360);

        var note = board.AddImageNote(picture, new BoardPoint(0, 0));

        Assert.AreEqual(376, note.Width);
        Assert.AreEqual(224, note.Height);
        Assert.AreEqual((720, 360), PictureFootprint.PixelSize(picture));
    }

    [TestMethod]
    [CoversNode("note-image")]
    public void AFileThatIsNoPicture_HasNoPixelSize() =>
        Assert.IsNull(PictureFootprint.PixelSize(Ordinary("fake.png", "not a picture")));

    // ── What the AI tools read ───────────────────────────────────────────────

    [TestMethod]
    [CoversNode("scratchpad-ai-act-scratchpad-list-notes")]
    public void ASnapshot_SaysHowLongANoteHasLeft()
    {
        var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var note = new PostItNote { Content = "x", X = 10.7, Width = 200, Height = 150 };

        Assert.AreEqual("pinned", NoteSnapshot.Of(note, now).TimeLeft);
        Assert.IsTrue(NoteSnapshot.Of(note, now).Pinned);

        note.ExpiresAt = now.AddHours(2).AddMinutes(5);
        Assert.AreEqual("2h 5m left", NoteSnapshot.Of(note, now).TimeLeft);

        note.ExpiresAt = now.AddMinutes(40);
        Assert.AreEqual("40m left", NoteSnapshot.Of(note, now).TimeLeft);

        note.ExpiresAt = now.AddMinutes(-1);
        Assert.AreEqual("expiring", NoteSnapshot.Of(note, now).TimeLeft);

        Assert.AreEqual(8, NoteSnapshot.Of(note, now).Id.Length, "the short id the read tools take");
        Assert.AreEqual(10, NoteSnapshot.Of(note, now).X);
    }

    // ── Notes kept before they were Markdown ─────────────────────────────────

    private const string Section =
        "<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xml:space=\"preserve\">" +
        "<Paragraph><Run>first line</Run><LineBreak/><Run>second </Run><Run FontWeight=\"Bold\">bold</Run></Paragraph>" +
        "<Paragraph><Run>last paragraph</Run></Paragraph></Section>";

    [TestMethod]
    [CoversNode("postit-editor")]
    public void AKeptSection_IsReadAsTheWordsItShowed() =>
        Assert.AreEqual("first line\nsecond bold\nlast paragraph", LegacyNoteContent.PlainText(Section));

    [TestMethod]
    [CoversNode("postit-editor")]
    public void MarkdownAndBrokenSections_AreLeftAlone()
    {
        Assert.IsNull(LegacyNoteContent.PlainText("# a heading"));
        Assert.IsNull(LegacyNoteContent.PlainText("<Section><Paragraph>unclosed"));
        Assert.IsNull(LegacyNoteContent.PlainText(null));
    }

    [TestMethod]
    [CoversNode("postit-editor")]
    public void AKeptSection_IsReadOnceOnLoad_AndKeptAsItsWords()
    {
        _store.Save(new PostItNote { Content = Section });

        using var board = Board();

        Assert.AreEqual("first line\nsecond bold\nlast paragraph", board.Notes.Single().Content);
        Assert.AreEqual("first line\nsecond bold\nlast paragraph", _store.LoadAll().Single().Content, "kept as its words from then on");
    }
}
