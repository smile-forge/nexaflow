using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Scratchpad.ClientTools;
using Nexaflow.Features.Scratchpad.Models;
using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Localization;
using System.Collections.ObjectModel;
using System.IO;

namespace Nexaflow.Features.Scratchpad.ViewModels;

public sealed partial class ScratchpadViewModel : ObservableObject, IDisposable, IPageViewModel
{
    private readonly PostItStore      _store;
    private readonly ScratchpadConfig _config;
    private readonly IShellServices   _shellServices;
    /// <summary>The file system a note's pictures are read through.</summary>
    private readonly IVirtualFileSystem _files;

    private readonly IUiTimer         _expiryTimer;
    private readonly Random           _rng = Random.Shared;

    private readonly Dictionary<Guid, IUiTimer> _saveTimers = [];

    public ObservableCollection<PostItViewModel> Notes           { get; } = [];
    public ObservableCollection<PostItViewModel> RecycleBinNotes { get; } = [];

    [ObservableProperty] private bool   _showingRecycleBin;
    [ObservableProperty] private double _scale    = 1.0;
    [ObservableProperty] private double _offsetX  = 0;
    [ObservableProperty] private double _offsetY  = 0;
    [ObservableProperty] private string _statusText = string.Empty;

    public ScratchpadViewModel(ScratchpadConfig config, IShellServices shellServices, IVirtualFileSystem files)
        : this(config, new PostItStore(), shellServices, files)
    {
    }

    public ScratchpadViewModel(ScratchpadConfig config, PostItStore store, IShellServices shellServices, IVirtualFileSystem files)
    {
        _config        = config;
        _shellServices = shellServices;
        _store         = store;
        _files         = files;

        LoadNotes();
        PurgeRecycleBinOnStartup();
        UpdateStatus();

        _expiryTimer = shellServices.CreateUiTimer(TimeSpan.FromSeconds(60), CheckExpiry);
        _expiryTimer.Start();
    }

    /// <summary>Puts the saved notes on the board. A note still kept as a flow-document section is read as its words, once, and kept so.</summary>
    private void LoadNotes()
    {
        foreach (var note in _store.LoadAll())
        {
            if (LegacyNoteContent.PlainText(note.Content) is { } words)
            {
                note.Content = words;
                _store.Save(note);
            }
            AddNoteViewModel(note);
        }
    }

    private PostItViewModel AddNoteViewModel(PostItNote note)
    {
        var vm = Wire(new PostItViewModel(note));
        Notes.Add(vm);
        return vm;
    }

    /// <summary>Joins a note to this board: its saving, its removal, its place in the z-order, its lifetime, its links, its attachments
    /// and the previews fetched for them.</summary>
    private PostItViewModel Wire(PostItViewModel vm)
    {
        var id = vm.Note.Id;
        vm.RequestRemove       = RemoveNote;
        vm.RequestSave         = ScheduleSave;
        vm.GetMaxZIndex        = () => Notes.Count > 0 ? Notes.Max(n => n.ZIndex) : 0;
        vm.GetNoteLifetime     = () => _config.GetNoteLifetime();
        vm.OpenUrl             = HandleLink;
        vm.AttachmentDirectory = _store.AttachmentDir(id);
        vm.Pictures            = PicturesOf(id);
        vm.RequestUrlPreview   = (url, onReady) => QueueUrlPreview(id, url, onReady);
        return vm;
    }

    /// <summary>The pictures a note shows: those kept in its attachment folder.</summary>
    private DocumentPictures PicturesOf(Guid note) => new(_files, _store.AttachmentDir(note));

    /// <summary>Routes a clicked link (file path or http(s) URL) to the shell's object dispatch;
    /// the file-system / web feature claims it. Returns false when unclaimed so the markdown
    /// renderer falls back to opening it in the OS browser.</summary>
    private bool HandleLink(string url) => _shellServices?.HandleObject(url) ?? false;

    /// <summary>Queues a background fetch of a URL's preview (downloading any image into the note's
    /// attachment folder) and invokes <paramref name="onReady"/> on the UI thread with the markdown.</summary>
    private void QueueUrlPreview(Guid noteId, string url, Action<string> onReady)
    {
        if (_shellServices is null) return;
        var task = new UrlPreviewTask(url, _store.EnsureAttachmentDir(noteId));
        _shellServices.QueueBackgroundTask(task, onComplete: ok =>
        {
            if (ok && task.PreviewMarkdown is { } md) onReady(md);
        });
    }

    // ── Commands ─────────────────────────────────────────────────────────

    /// <summary>A new post-it centred on <paramref name="at"/> (notes are 200 wide),
    /// with a fresh z-order, slight random tilt and the configured lifetime.</summary>
    private PostItNote CreateNoteAt(BoardPoint at, string content = "") => new()
    {
        Content   = content,
        X         = at.X - 100,
        Y         = at.Y - 100,
        ZIndex    = Notes.Count > 0 ? Notes.Max(n => n.ZIndex) + 1 : 1,
        Rotation  = (_rng.NextDouble() * 16) - 8,
        ExpiresAt = DateTimeOffset.Now + _config.GetNoteLifetime()
    };

    /// <summary>Saves <paramref name="note"/> and puts it on the board.</summary>
    private PostItViewModel PutOnBoard(PostItNote note)
    {
        _store.Save(note);
        var vm = AddNoteViewModel(note);
        UpdateStatus();
        return vm;
    }

    public PostItViewModel AddNote(BoardPoint at)
    {
        var vm = PutOnBoard(CreateNoteAt(at));
        vm.StartInEdit = true;   // freshly created empty note opens ready to type
        return vm;
    }

    /// <summary>Creates a plain text/markdown note.</summary>
    public PostItViewModel AddNoteWithContent(string content, BoardPoint at) => PutOnBoard(CreateNoteAt(at, content));

    /// <summary>Creates an image post-it from a dropped image file: copies the file into the note's
    /// attachment folder (it then follows the note's lifetime) and renders it via <c>![](name)</c>.</summary>
    public PostItViewModel AddImageNote(string sourcePath, BoardPoint at)
    {
        var note = CreateNoteAt(at);
        var dir  = _store.EnsureAttachmentDir(note.Id);
        if (DroppedMedia.CopyImageInto(sourcePath, dir) is { } fileName)
        {
            note.Content = DroppedMedia.EmbedMarkdown(fileName);
            PictureFootprint.Fit(note, Path.Combine(dir, fileName));
        }
        else
        {
            note.Content = DroppedMedia.FileLinkMarkdown(sourcePath);   // couldn't copy → link instead
        }
        return PutOnBoard(note);
    }

    /// <summary>Creates an image post-it from a raw bitmap (e.g. a browser image drag with no file):
    /// encodes it as PNG into the note's attachment folder.</summary>
    public PostItViewModel AddBitmapNote(byte[] png, BoardPoint at)
    {
        var note = CreateNoteAt(at);
        var dir  = _store.EnsureAttachmentDir(note.Id);
        if (DroppedMedia.SaveImageInto(png, dir) is { } fileName)
        {
            note.Content = DroppedMedia.EmbedMarkdown(fileName);
            PictureFootprint.Fit(note, Path.Combine(dir, fileName));
        }
        return PutOnBoard(note);
    }

    /// <summary>Creates a post-it with a clickable link to a non-image file or folder. Clicking it
    /// routes through the shell so it opens with its default action (see <see cref="HandleLink"/>).</summary>
    public PostItViewModel AddFileLinkNote(string path, BoardPoint at) => PutOnBoard(CreateNoteAt(at, DroppedMedia.FileLinkMarkdown(path)));

    /// <summary>A note holding a file that came as content only — a mail's attachment, a file out of a zip — kept in
    /// the note's attachments and linked there.</summary>
    public PostItViewModel AddAttachedFileNote(string path, BoardPoint at)
    {
        var note = CreateNoteAt(at);
        var kept = DroppedMedia.KeepIn(path, _store.EnsureAttachmentDir(note.Id));
        note.Content = DroppedMedia.FileLinkMarkdown(kept ?? path);
        return PutOnBoard(note);
    }

    /// <summary>Creates a post-it showing the bare URL immediately, then queues a background task to
    /// replace it with a rich preview (title, description, downloaded image) — see <see cref="UrlPreviewTask"/>.</summary>
    public PostItViewModel AddUrlNote(string url, BoardPoint at)
    {
        var vm = PutOnBoard(CreateNoteAt(at, url));

        // The note is the single URL block; on completion swap its whole content for the preview.
        // (onReady runs on the UI thread; setting Content triggers the debounced save.)
        QueueUrlPreview(vm.Note.Id, url, md => vm.Content = md);
        return vm;
    }

    /// <summary>
    /// Notes for what was dropped or pasted on the board at <paramref name="at"/>: a picture file becomes a picture note; any other file a
    /// link to it, or — where it came as content only, a mail's attachment say — a copy kept with the note; a picture with no file a picture
    /// note; a single web address a link note that fetches its preview; anything else the words or Markdown it carries. Several files
    /// cascade so none hides another. Nothing, where it carries none of these.
    /// </summary>
    public IReadOnlyList<PostItViewModel> AddFromPayload(IDragPayload payload, BoardPoint at)
    {
        if (payload.CarriesFiles())
        {
            // Content has no place of its own to link to, so the note keeps it.
            bool contentOnly = !payload.Contains(DragKinds.Files);
            var files = payload.FilesOnDisk();
            var added = new List<PostItViewModel>(files.Count);
            for (int i = 0; i < files.Count; i++)
            {
                var pt = at.Offset(i * 24, i * 24);
                added.Add(DroppedMedia.IsImageFile(files[i]) ? AddImageNote(files[i], pt)
                        : contentOnly                        ? AddAttachedFileNote(files[i], pt)
                        :                                      AddFileLinkNote(files[i], pt));
            }
            return added;
        }

        // A browser's picture with no file behind it.
        if (payload.Image() is { } png) return [AddBitmapNote(png, at)];

        if (DroppedMedia.TryGetSingleUrl(payload, out var url)) return [AddUrlNote(url, at)];

        var content = ContentClipboard.Read(payload).Markdown;
        return string.IsNullOrEmpty(content) ? [] : [AddNoteWithContent(content, at)];
    }

    /// <summary>Creates a board note from the AI: the given content on a fixed white, diagonally-rounded
    /// note — a consistent look so AI-authored notes are easy to spot. Placed near the current viewport
    /// centre with a slight cascade so successive notes don't perfectly overlap. Returns its snapshot.</summary>
    public NoteSnapshot AddNoteFromAi(string content)
    {
        var cascade = Notes.Count % 8;
        var note    = CreateNoteAt(ViewportCenter().Offset(cascade * 24, cascade * 24), content);
        note.Color  = "White";
        note.Shape  = "DiagonalsRounded";

        return NoteSnapshot.Of(PutOnBoard(note).Note, DateTimeOffset.Now);
    }

    [RelayCommand]
    private void ToggleRecycleBin()
    {
        ShowingRecycleBin = !ShowingRecycleBin;
        if (ShowingRecycleBin) LoadRecycleBin();
    }

    [RelayCommand]
    private void EmptyRecycleBin()
    {
        if (_shellServices is null) { EmptyRecycleBinConfirmed(); return; }

        _shellServices.ShowConfirmation(
            Str.Get("Scratchpad.Bin.Empty"),
            Str.Get("Scratchpad.Bin.EmptyConfirm"),
            onConfirm: EmptyRecycleBinConfirmed,
            onCancel:  () => { });
    }

    internal void EmptyRecycleBinConfirmed()
    {
        _store.EmptyRecycleBin();
        RecycleBinNotes.Clear();
    }

    [RelayCommand]
    private void RestoreNote(PostItViewModel vm)
    {
        _store.RestoreFromRecycleBin(vm.Note);
        RecycleBinNotes.Remove(vm);
        vm.ExpiresAt = null;
        Notes.Add(Wire(vm));
        UpdateStatus();
    }

    [RelayCommand]
    private void DeleteFromBin(PostItViewModel vm)
    {
        _store.Delete(vm.Note);
        RecycleBinNotes.Remove(vm);
    }

    public void ZoomToFitWithViewport(double viewW, double viewH)
    {
        if (Notes.Count == 0) { Scale = 1; OffsetX = 0; OffsetY = 0; return; }

        var minX = Notes.Min(n => n.X);
        var minY = Notes.Min(n => n.Y);
        var maxX = Notes.Max(n => n.X + n.Width);
        var maxY = Notes.Max(n => n.Y + n.Height);

        var contentW = maxX - minX;
        var contentH = maxY - minY;
        const double padding = 60;

        var scaleX = (viewW - padding * 2) / contentW;
        var scaleY = (viewH - padding * 2) / contentH;
        Scale = Math.Clamp(Math.Min(scaleX, scaleY), 0.1, 4.0);

        OffsetX = padding - minX * Scale;
        OffsetY = padding - minY * Scale;
    }

    // ── Expiry ───────────────────────────────────────────────────────────

    private void CheckExpiry()
    {
        var now     = DateTimeOffset.Now;
        var expired = Notes.Where(n => n.ExpiresAt.HasValue && n.ExpiresAt.Value <= now).ToList();
        foreach (var vm in expired)
        {
            _store.MoveToRecycleBin(vm.Note);
            Notes.Remove(vm);
        }

        foreach (var vm in Notes)
            vm.RefreshTimeDisplay();

        if (expired.Count == 0) return;
        if (ShowingRecycleBin) LoadRecycleBin();
        UpdateStatus();
    }

    private void PurgeRecycleBinOnStartup()
        => _store.PurgeRecycleBin(_config.GetRetentionDays());

    // ── Persistence ──────────────────────────────────────────────────────

    private void RemoveNote(PostItViewModel vm)
    {
        _store.MoveToRecycleBin(vm.Note);
        Notes.Remove(vm);
        if (ShowingRecycleBin) LoadRecycleBin();
        CancelSave(vm.Note.Id);
        UpdateStatus();
    }

    private void ScheduleSave(PostItViewModel vm)
    {
        var id = vm.Note.Id;
        if (_saveTimers.TryGetValue(id, out var existing))
        {
            existing.Restart();
            return;
        }

        var timer = _shellServices.CreateUiDelay(TimeSpan.FromMilliseconds(400), () =>
        {
            CancelSave(id);
            _store.Save(vm.Note);
        });
        _saveTimers[id] = timer;
        timer.Start();
    }

    private void CancelSave(Guid id)
    {
        if (_saveTimers.Remove(id, out var t)) t.Dispose();
    }

    private void LoadRecycleBin()
    {
        RecycleBinNotes.Clear();
        foreach (var note in _store.LoadRecycleBin())
            RecycleBinNotes.Add(new PostItViewModel(note));
    }

    private void UpdateStatus()
        => StatusText = Notes.Count == 1 ? Str.Format("Scratchpad.Status.NoteCountOneFormat", Notes.Count)
                                         : Str.Format("Scratchpad.Status.NoteCountManyFormat", Notes.Count);

    private BoardPoint ViewportCenter() => new(-OffsetX / Scale + 400, -OffsetY / Scale + 300);

    public void Dispose()
    {
        _expiryTimer.Dispose();
        foreach (var t in _saveTimers.Values) t.Dispose();
        _saveTimers.Clear();
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    public string GetContext()
    {
        var bin = ShowingRecycleBin ? " The recycle bin is showing." : string.Empty;
        if (Notes.Count == 0) return "Scratchpad: empty." + bin;

        // A per-colour breakdown so the model knows what's on the board before reading anything
        // (e.g. it can act on "look at the green notes" directly).
        var byColour = Notes.GroupBy(n => n.Color)
                            .OrderByDescending(g => g.Count())
                            .Select(g => $"{g.Count()} {g.Key}");
        return $"Scratchpad: {Notes.Count} note(s) ({string.Join(", ", byColour)})." + bin;
    }

    /// <summary>The scratchpad is a single per-workspace board — a stable constant scope so its note tools
    /// don't collapse first-wins against another pinned page (aspect-4 disambiguation).</summary>
    public string? GetSecurityContext() => "scratchpad";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new ScratchpadListNotesTool(this),
        new ScratchpadReadNotesTool(this),
        new ScratchpadAddNoteTool(this),
        .. ScratchpadBoardTools.For(this),
    ];

    public string GetAiSystemPromptGuidance() =>
        "This is a scratchpad of sticky notes — each has a colour, a shape and markdown content. Use " +
        "scratchpad_list_notes to see what's on the board, scratchpad_read_notes to read note content, and " +
        "scratchpad_add_note to add one. Reads can be filtered by colour (Yellow/Blue/Green/Pink/Orange/" +
        "Purple/White) or shape, so a request like \"look at the green notes\" maps to a colour filter. " +
        "scratchpad_style_note recolours, reshapes, pins and layers a note; scratchpad_remove_note sends one to the " +
        "recycle bin, which scratchpad_list_recycle_bin lists and scratchpad_restore_note brings a note back from it.";

    /// <summary>Snapshot of the notes currently on the board (excludes the recycle bin), front-most first,
    /// for the read-only AI tools. A copy, so the tools never touch the live UI collection.</summary>
    public IReadOnlyList<NoteSnapshot> SnapshotNotes()
    {
        var now = DateTimeOffset.Now;
        return Notes.OrderByDescending(n => n.ZIndex).Select(n => NoteSnapshot.Of(n.Note, now)).ToList();
    }

    /// <summary>The notes now in the recycle bin, read again from the store, in the bin's own order.</summary>
    internal IReadOnlyList<NoteSnapshot> RecycleBinSnapshot()
    {
        LoadRecycleBin();
        var now = DateTimeOffset.Now;
        return RecycleBinNotes.Select(n => NoteSnapshot.Of(n.Note, now)).ToList();
    }

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the board is changed from, and returns what it answered.</summary>
    internal Task<ToolResult> RunOnBoardAsync(Func<ToolResult> act) => _shellServices.RunOnUiAsync(() => Task.FromResult(act()));
}
