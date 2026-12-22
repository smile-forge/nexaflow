using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Model;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Writing.ViewModels;

/// <summary>
/// The file's side of the page, the same for every format: the document read-only until the reader starts editing, the file held against
/// other writers while they do (<see cref="WritingSession"/>), watched for a change made elsewhere while they don't — and saved.
/// </summary>
public sealed partial class WritingViewModel
{
    /// <summary>Whether the reader is editing: the surfaces take writing, and the file is held against other writers where it can be.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    private bool _isEditing;

    /// <summary>True while the file is written — the document is held read-only meanwhile.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(SaveAsCommand), nameof(ToggleEditingCommand))]
    private bool _isBusy;

    /// <summary>Whether the surfaces take no writing: outside editing, and while the file is written.</summary>
    public bool IsReadOnly => !IsEditing || IsBusy;

    /// <summary>Whether the page offers editing at all: not of a kind of document it only reads (<see cref="IWritingFormat.CanBeEdited"/>).</summary>
    public bool OffersEditing => Format.CanBeEdited;

    /// <summary>Raised whenever <see cref="IsDirty"/> changes, so the page registration can mark the tab.</summary>
    public event Action<bool>? DirtyChanged;

    /// <summary>Whether the banner saying the file changed on disk is up.</summary>
    [ObservableProperty] private bool _isChangedOnDisk;

    /// <summary>What the banner says.</summary>
    [ObservableProperty] private string _changedOnDiskMessage = string.Empty;

    /// <summary>
    /// Whether the banner offers the file as it now is: it changed while the reader was writing in a document it could not be held under — one
    /// in an archive or on a location — so what they wrote stays until they choose.
    /// </summary>
    [ObservableProperty] private bool _canReloadFromDisk;

    /// <summary>
    /// Keeps where the reader stands before the document is read again, and returns what puts them back there once it is. Set by the view,
    /// which knows the caret and what is on screen.
    /// </summary>
    public Func<Action>? HoldPlace { get; set; }

    /// <summary>How long the changed-on-disk banner shows, at the least.</summary>
    private static readonly TimeSpan BannerShown = TimeSpan.FromSeconds(3);

    /// <summary>What the page waits on time with: the banner's showing.</summary>
    private readonly TimeProvider _time;

    /// <summary>The file watched for a change made elsewhere, for the page's lifetime; null until it is read, and where there is no file.</summary>
    private IFileWatch? _watch;

    /// <summary>Whether the page is on screen: a change made while it is away is heard as one when it comes back.</summary>
    private bool _onScreen = true;

    /// <summary>The last read of the file started on the page's own — the first, or one again after a change on disk.</summary>
    private Task _reading = Task.CompletedTask;

    /// <summary>Done once what the page started on its own is.</summary>
    internal Task Settled => Task.WhenAll(Loaded, _reading);

    /// <summary>Set once the page is closed, after which nothing more is watched.</summary>
    private bool _released;

    partial void OnIsDirtyChanged(bool value) => DirtyChanged?.Invoke(value);

    // ── Editing ─────────────────────────────────────────────────────────────

    /// <summary>Starts editing, or stops — asking first where what was written would be lost.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleEditing))]
    private async Task ToggleEditing()
    {
        if (IsEditing) await StopEditingAsync();
        else await EnsureEditingAsync();
    }

    private bool CanToggleEditing => OffersEditing && !IsBusy;

    /// <summary>
    /// Starts editing, from the file as it now is: one changed since it was read is read again first. Nothing is held while it is edited, so
    /// another program may go on writing it — which the page says — and a save over what it wrote asks first.
    /// </summary>
    internal async Task EnsureEditingAsync()
    {
        if (IsEditing || !OffersEditing) return;

        if (_session.ChangedSinceRead) await ReloadAsync();

        IsEditing = true;
        Watching();
    }

    /// <summary>Stops editing: what was written and not saved goes, once the reader says so, and so does the hold against other writers.</summary>
    private async Task StopEditingAsync()
    {
        if (IsDirty && !await _shell.ConfirmAsync(Str.Get("Writing.Edit.DiscardTitle"), Str.Get("Writing.Edit.DiscardAsk"))) return;

        IsEditing = false;
        if (IsDirty) await ReloadAsync();
        Watching();
    }

    // ── Saving ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Writes the document to its file — packed, for a package — held against other writers again afterwards where it was; or, for a draft,
    /// to the file the reader picks (<see cref="SaveAs"/>).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        if (DraftFolder is not null)
        {
            await SaveAs();
            return;
        }

        IReadOnlyList<string> missing;
        try
        {
            IsBusy = true;
            Watching();
            try { missing = await _session.WriteAsync(Document.Current); }
            catch (WritingChangedOnDiskException)
            {
                // Another program wrote the file while it was edited: what it wrote is lost to this save, so the reader says so first.
                if (!await _shell.ConfirmAsync(Str.Get("Writing.Save.ChangedTitle"), Str.Format("Writing.Save.ChangedAskFormat", FileName))) return;
                missing = await _session.WriteAsync(Document.Current, overChanges: true);
            }
        }
        catch (WritingInUseException)
        {
            _shell.ShowError(Str.Format("Writing.Save.InUseFormat", FileName));
            return;
        }
        catch (Exception ex) when (Unwritable(ex))
        {
            _shell.ShowError(Str.Format("Writing.Error.SaveFailedFormat", ex.Message));
            return;
        }
        finally
        {
            IsBusy = false;
            Watching();
        }

        Saved();
        NotFound(missing);
    }

    /// <summary>Something to save, and nothing being saved: edits, or a draft not yet saved anywhere.</summary>
    private bool CanSave => !IsBusy && (IsDirty || DraftFolder is not null);

    /// <summary>
    /// Writes the document to a file the reader picks, offered beside it — or, for a draft, where the draft says — as one of the types its format
    /// offers, and makes it that file: the tab follows it, and so does the watch.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveAs))]
    private async Task SaveAs()
    {
        var offered = DraftFolder ?? Path.GetDirectoryName(FilePath);
        IReadOnlyList<SaveFileType> types = [.. Format.SaveTypesFor(FilePath).Select(type => new SaveFileType(type.Name, type.Extension))];
        if (await _shell.PickSaveFileAsync(Path.GetFileNameWithoutExtension(FilePath), types,
                                           string.IsNullOrEmpty(offered) ? null : offered) is not { } target) return;

        await SaveToAsync(target);
    }

    /// <summary>
    /// Writes the document to <paramref name="target"/> and makes it that file: the tab follows it, and so does the watch. False, with the
    /// reader told, where it could not be written.
    /// </summary>
    internal async Task<bool> SaveToAsync(string target)
    {
        var folder = DocumentFolder;
        WritingSavedAs saved;
        try
        {
            IsBusy = true;
            Watching();
            saved = await _session.WriteAsAsync(Document.Current, target);
        }
        catch (Exception ex) when (Unwritable(ex))
        {
            _shell.ShowError(Str.Format("Writing.Error.SaveFailedFormat", ex.Message));
            return false;
        }
        finally
        {
            IsBusy = false;
        }

        // A file that holds the document written another way: the page shows it as that file reads it from now on.
        if (saved.Text is { } respelled)
        {
            var putBack = HoldPlace?.Invoke();
            Document.Load(respelled);
            putBack?.Invoke();
        }

        FolderMoved(folder);
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(FileName));
        DraftFolder = null;
        WatchWork();
        Saved();
        _reading = WatchAsync();
        Moved?.Invoke(target);
        NotFound(saved.Missing);
        return true;
    }

    private bool CanSaveAs => !IsBusy;

    /// <summary>What was written is what the file holds now: nothing unsaved, nothing changed on disk to say, and the footer's size as written.</summary>
    private void Saved()
    {
        Document.MarkSaved();
        IsChangedOnDisk = CanReloadFromDisk = false;
        Counted();
    }

    /// <summary>Whether <paramref name="ex"/> is a file that would not be written, which is the reader's to hear of, not a fault of the page's.</summary>
    private static bool Unwritable(Exception ex) => ex is IOException or UnauthorizedAccessException or NotSupportedException;

    /// <summary>Whether <paramref name="ex"/> is a file that would not be read, which is the reader's to hear of.</summary>
    private static bool Unreadable(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException;

    // ── Reading again ───────────────────────────────────────────────────────

    /// <summary>
    /// Reads the file again, the reader kept where they stood and a search under way found again. Where there is no longer a file, or it
    /// will not be read, the document stays as it is.
    /// </summary>
    private async Task ReloadAsync()
    {
        var folder = DocumentFolder;
        ContentDocument? text;
        try
        {
            text = await _session.ReadAsync();
        }
        catch (Exception ex) when (Unreadable(ex))
        {
            _shell.ShowError(Str.Format("Writing.Error.OpenFailedFormat", FileName, ex.Message));
            return;
        }

        if (text is null) return;

        var putBack = HoldPlace?.Invoke();
        Document.Load(text);
        putBack?.Invoke();
        FolderMoved(folder);
        Counted();
    }

    /// <summary>Reads the file as it now is, where the reader agrees to lose what they wrote since it was read.</summary>
    [RelayCommand]
    private async Task ReloadFromDisk()
    {
        if (IsDirty && !await _shell.ConfirmAsync(Str.Get("Writing.Edit.DiscardTitle"), Str.Get("Writing.Reload.DiscardAsk"))) return;

        IsChangedOnDisk = CanReloadFromDisk = false;
        await ReloadAsync();
    }

    /// <summary>Reads the file as it now is, in place of what the page holds, as the Reload button does once the reader agrees — here the approval is the agreement.</summary>
    internal Task ReloadFromToolAsync() => _shell.RunOnUiAsync(async () =>
    {
        IsChangedOnDisk = CanReloadFromDisk = false;
        await ReloadAsync();
        return true;
    });

    /// <summary>The types the document can be saved as, by their extensions, with the dot.</summary>
    internal IReadOnlyList<string> SaveExtensions => [.. Format.SaveTypesFor(FilePath).Select(type => type.Extension)];

    /// <summary>Writes the document to <paramref name="target"/> on the UI thread, as Save as does once the reader has picked it.</summary>
    internal Task<bool> SaveToFromToolAsync(string target) => _shell.RunOnUiAsync(() => SaveToAsync(target));

    // ── Watching ────────────────────────────────────────────────────────────

    /// <summary>Starts watching the file, where there is one: once it is read, and again once it is saved as another.</summary>
    private async Task WatchAsync()
    {
        _watch?.Dispose();
        _watch = null;
        if (_released || !await _vfs.ExistsAsync(FilePath)) return;

        _watch = _shell.WatchFile(FilePath, OnFileChanged);
        Watching();
    }

    /// <summary>
    /// The watch on where a change made elsewhere is the reader's to hear of: on screen, not saving, and not editing a file held against other
    /// writers, which nothing else writes.
    /// </summary>
    private void Watching()
    {
        if (_watch is not null) _watch.Enabled = _onScreen && !IsBusy;
    }

    /// <summary>The page came on screen or went from it: changes made while it was away are heard as one when it is back.</summary>
    internal void OnScreen(bool shown)
    {
        _onScreen = shown;
        Watching();
    }

    /// <summary>
    /// The file changed on disk. Not editing, it is read again and the banner says so; editing a file that could not be held, what the reader
    /// wrote stays and the banner offers the file as it now is — or reads it again, where they have written nothing.
    /// </summary>
    private void OnFileChanged()
    {
        if (_released || IsBusy || !_session.MayHaveChanged) return;

        if (IsEditing && IsDirty)
        {
            ChangedOnDiskMessage = Str.Get("Writing.Status.ChangedWhileEditing");
            CanReloadFromDisk = true;
            IsChangedOnDisk = true;
            return;
        }

        _reading = ShowChangedOnDiskAsync();
    }

    /// <summary>
    /// Says the file changed on disk and reads it again — the saying kept up for <see cref="BannerShown"/> from the change, and until the
    /// reading is done where that takes longer.
    /// </summary>
    private async Task ShowChangedOnDiskAsync()
    {
        ChangedOnDiskMessage = Str.Get("Writing.Status.ChangedOnDisk");
        CanReloadFromDisk = false;
        IsChangedOnDisk = true;

        var shown = Task.Delay(BannerShown, _time);
        await ReloadAsync();
        await shown;

        if (!CanReloadFromDisk) IsChangedOnDisk = false;
    }
}
