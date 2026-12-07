using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Scratchpad.Models;
using Nexaflow.Features.Scratchpad.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Features.Scratchpad.ViewModels;

public sealed partial class PostItViewModel : ObservableObject
{
    public PostItNote Note { get; }

    /// <summary>The note's words, shown and written in by its editor — the document says itself when it changes, and what it holds is copied into the note to be saved.</summary>
    public EditedDocument Document { get; }

    /// <summary>The note's words, whole. Setting it loads the note's document in their place, which is what replacing a note's words is.</summary>
    public string Content
    {
        get => Document.ToString();
        set
        {
            if (!string.Equals(Document.ToString(), value ?? string.Empty, StringComparison.Ordinal)) Document.Load(value);
        }
    }
    [ObservableProperty] private double  _x;
    [ObservableProperty] private double  _y;
    [ObservableProperty] private double  _width;
    [ObservableProperty] private double  _height;
    [ObservableProperty] private double  _rotation;
    [ObservableProperty] private int     _zIndex;
    [ObservableProperty] private string  _color;
    [ObservableProperty] private string  _shape;
    [ObservableProperty] private DateTimeOffset? _expiresAt;

    /// <summary>Transient (not persisted): the note's attachment folder, where a picture dropped on it is kept.
    /// Set by ScratchpadViewModel from the store.</summary>
    [ObservableProperty] private string? _attachmentDirectory;

    /// <summary>Transient (not persisted): the pictures the note shows, read from its attachment folder.
    /// Set by ScratchpadViewModel with the folder.</summary>
    [ObservableProperty] private IContentPictures? _pictures;

    public bool IsPinned => ExpiresAt is null;

    // ── "?" page search (all transient — never persisted) ─────────────────────

    /// <summary>True when a page search matched this note's content.</summary>
    [ObservableProperty] private bool _isSearchHit;

    /// <summary>True when a page search is running and this note did <em>not</em> match — the board hides
    /// it rather than leaving the user to spot the marked ones among fifty.</summary>
    [ObservableProperty] private bool _isHiddenBySearch;

    /// <summary>The query to paint inside this note's body, or null for none. The control watches it and
    /// hands it to the editor, which highlights the rendered words — the view-model has no document to
    /// paint and the editor has no idea what a page search is.</summary>
    [ObservableProperty] private Nexaflow.Features.Common.Search.TextSearchMatcher? _searchMatcher;

    /// <summary>Transient (not persisted): the view enters edit mode on load when set —
    /// used so a freshly created empty note is immediately editable.</summary>
    public bool StartInEdit { get; set; }

    /// <summary>First 15 characters of the first non-empty content line — shown in the recycle bin.</summary>
    public string RecycleBinLabel
    {
        get
        {
            var line = (Content ?? string.Empty)
                .Split('\n')
                .Select(l => l.Trim())
                .FirstOrDefault(l => l.Length > 0) ?? string.Empty;
            return line.Length <= 15 ? line : line[..15];
        }
    }

    public string TimeRemainingText
    {
        get
        {
            if (ExpiresAt is null) return "📌";
            var remaining = ExpiresAt.Value - DateTimeOffset.Now;
            if (remaining <= TimeSpan.Zero) return "⏰";
            if (remaining.TotalHours >= 1)
                return $"⏱ {(int)remaining.TotalHours}h {remaining.Minutes:D2}m";
            return $"⏱ {remaining.Minutes}m";
        }
    }

    /// <summary>Invoked when this note should be removed from the board.</summary>
    public Action<PostItViewModel>? RequestRemove { get; set; }

    /// <summary>Invoked after any property change that needs persistence.</summary>
    public Action<PostItViewModel>? RequestSave { get; set; }

    /// <summary>Returns the highest ZIndex among all sibling notes (for BringToFront).</summary>
    public Func<int>? GetMaxZIndex { get; set; }

    /// <summary>Returns the configured lifetime for new/unpinned notes.</summary>
    public Func<TimeSpan>? GetNoteLifetime { get; set; }

    /// <summary>Handles a clicked link (file path or URL) via the shell's object dispatch.
    /// Returns true if a feature claimed it; false lets the renderer fall back to the OS browser.
    /// Wired by ScratchpadViewModel via IShellServices.</summary>
    public Func<string, bool>? OpenUrl { get; set; }

    /// <summary>Fetches a URL preview (title/description/image) in the background and calls back with the
    /// markdown to swap in for the pasted/dropped URL block. Wired by ScratchpadViewModel (which owns the
    /// store + shell). No-op when unavailable.</summary>
    public Action<string, Action<string>>? RequestUrlPreview { get; set; }

    public PostItViewModel(PostItNote note)
    {
        Note      = note;
        Document  = new EditedDocument(note.Content);
        Document.Changed += (_, _) => OnPropertyChanged(nameof(Content));
        _x        = note.X;
        _y        = note.Y;
        _width    = note.Width;
        _height   = note.Height;
        _rotation = note.Rotation;
        _zIndex   = note.ZIndex;
        _color    = note.Color;
        _shape    = note.Shape;
        _expiresAt = note.ExpiresAt;
    }

    public void RefreshTimeDisplay() => OnPropertyChanged(nameof(TimeRemainingText));

    // ── What is dropped on the note, or pasted into it ───────────────────────

    /// <summary>
    /// What <paramref name="data"/> comes to in this note's Markdown — a link as itself, anything else kept beside the note and written as a
    /// reference to it (<see cref="DroppedMedia.ToMarkdown"/>). Null where it is nothing this note keeps. The editor writes it where it was let
    /// go or at the caret.
    /// <para>
    /// A link is fetched for its title and description after the fact, and what comes back is written over the bare link in this note's own
    /// words (<see cref="WriteOverLink"/>) — by then the reader may have typed anywhere, and where the caret is is the editor's business.
    /// </para>
    /// </summary>
    public string? MarkdownFor(IDragPayload data)
    {
        if (!DroppedMedia.TryGetSingleUrl(data, out var url)) return DroppedMedia.ToMarkdown(data, AttachmentDirectory);

        RequestUrlPreview?.Invoke(url, preview => WriteOverLink(url, preview));
        return url;
    }

    /// <summary>
    /// What a paste of <paramref name="data"/> writes into the note: a picture, a file or a link kept with the note and shown in it, or else
    /// the words and Markdown it carries. Null where it carries neither.
    /// </summary>
    public ContentPaste? PasteOf(IDragPayload data)
    {
        if (DroppedMedia.IsKept(data) && MarkdownFor(data) is { Length: > 0 } markdown) return new ContentPaste(string.Empty, markdown);

        var read = ContentClipboard.Read(data);
        return read.Words.Length > 0 || read.Markdown.Length > 0 ? read : null;
    }

    /// <summary>Writes <paramref name="markdown"/> over the one bare <paramref name="url"/> in the note, wherever it now stands.</summary>
    private void WriteOverLink(string url, string markdown)
    {
        var at = Content.IndexOf(url, StringComparison.Ordinal);
        if (at >= 0) Document.Write(ContentChange.Write(at, url.Length, markdown));
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        switch (e.PropertyName)
        {
            case nameof(Content):
                Note.Content = Document.ToString();
                OnPropertyChanged(nameof(RecycleBinLabel));
                break;
            case nameof(X):        Note.X        = X;        break;
            case nameof(Y):        Note.Y        = Y;        break;
            case nameof(Width):    Note.Width    = Width;    break;
            case nameof(Height):   Note.Height   = Height;   break;
            case nameof(Rotation): Note.Rotation = Rotation; break;
            case nameof(ZIndex):   Note.ZIndex   = ZIndex;   break;
            case nameof(Color):    Note.Color    = Color;    break;
            case nameof(Shape):    Note.Shape    = Shape;    break;
            case nameof(ExpiresAt):
                Note.ExpiresAt = ExpiresAt;
                OnPropertyChanged(nameof(IsPinned));
                OnPropertyChanged(nameof(TimeRemainingText));
                break;
        }

        if (!Transient.Contains(e.PropertyName)) RequestSave?.Invoke(this);
    }

    /// <summary>What the note shows or is being looked at through rather than what it is: a change to one of these is not saved.</summary>
    private static readonly HashSet<string?> Transient =
    [
        nameof(TimeRemainingText), nameof(IsPinned), nameof(RecycleBinLabel), nameof(AttachmentDirectory), nameof(Pictures),
        nameof(IsSearchHit), nameof(IsHiddenBySearch), nameof(SearchMatcher),
    ];

    [RelayCommand]
    private void ChangeColor(string color) => Color = color;

    [RelayCommand]
    private void ChangeShape(string shape) => Shape = shape;

    /// <summary>
    /// Toggles pin state. If pinned → unpin (restarts timer). If counting down → pin permanently.
    /// Clicking the timer badge calls this.
    /// </summary>
    [RelayCommand]
    private void TogglePin()
    {
        if (IsPinned)
            ExpiresAt = DateTimeOffset.Now + (GetNoteLifetime?.Invoke() ?? TimeSpan.FromHours(2));
        else
            ExpiresAt = null;
    }

    [RelayCommand]
    private void BringToFront()
    {
        ZIndex = (GetMaxZIndex?.Invoke() ?? 0) + 1;
    }

    [RelayCommand]
    private void SendToBack() => ZIndex = 0;

    [RelayCommand]
    private void Remove() => RequestRemove?.Invoke(this);
}
