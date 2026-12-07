using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Compressed.ClientTools;
using Nexaflow.Features.Compressed.Model;
using Nexaflow.Features.Compressed.Services;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Compressed.ViewModels;

/// <summary>
/// The Compressed inspector: the archive's facts on the left, its entries as an indented tree beside them, and the actions down the
/// right. What the archive holds is read into its model (<see cref="ArchiveContents"/>), and everything done to it is the archive's
/// own (<see cref="ArchiveFile"/>), through <see cref="IVirtualFileSystem"/>, so it works for any registered format wherever the
/// archive is. This shows them: the facts as text, the rows open folders reveal, the overlays an action asks through, and what it
/// is doing.
/// </summary>
public sealed partial class CompressedViewModel : ObservableObject, IPageViewModel
{
    private readonly IShellServices _shell;
    private readonly ArchiveFile _archive;
    private readonly ArchiveSignatureService _signer;
    private readonly IArchiveEncryptor? _encryptor;

    // ── Overlays (choice picker + password) ────────────────────────────────────
    [ObservableProperty] private bool _choiceVisible;
    [ObservableProperty] private string _choiceTitle = string.Empty;
    [ObservableProperty] private bool _choiceAsGrid;   // Convert: icon-badge grid. Recompress: plain list.
    [ObservableProperty] private bool _choiceAsList = true;
    public ObservableCollection<ChoiceOption> ChoiceOptions { get; } = [];
    private Func<string, Task>? _choiceAction;

    [ObservableProperty] private bool _passwordVisible;
    [ObservableProperty] private string _passwordTitle = string.Empty;

    /// <summary>What is typed into the password overlay — cleared as it is submitted or cancelled, so it is held no longer than the
    /// overlay is open.</summary>
    [ObservableProperty] private string _password = string.Empty;
    private Func<string, Task>? _passwordAction;

    [ObservableProperty] private string _archivePath = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;

    // ── Metadata pane ─────────────────────────────────────────────────────────
    [ObservableProperty] private string _format = string.Empty;
    [ObservableProperty] private string _entryCountText = string.Empty;
    [ObservableProperty] private string _totalSizeText = string.Empty;
    [ObservableProperty] private string _compressedSizeText = string.Empty;
    [ObservableProperty] private string _ratioText = string.Empty;
    [ObservableProperty] private string _encryptionText = string.Empty;
    [ObservableProperty] private string _signatureText = Str.Get("Compressed.Signature.Unsigned");
    [ObservableProperty] private string? _comment;
    [ObservableProperty] private bool _hasComment;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _isBusy;

    // ── Capability gates (drive the action-bar button enablement) ──────────────
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddFileCommand))]
    private bool _canModify;
    [ObservableProperty] private bool _canEncrypt;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignCommand))]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RecompressCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConvertCommand))]
    [NotifyCanExecuteChangedFor(nameof(EncryptCommand))]
    private bool _isRecognised;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(VerifyCommand))]
    private bool _hasSignature;

    /// <summary>The rows on screen: every top-level entry and, beneath each open folder, what it holds — narrowed by a "?" search.</summary>
    public ObservableCollection<ArchiveNode> VisibleRows { get; } = [];

    /// <summary>What the archive holds, as last read; null while it is not, or no handler recognises it.</summary>
    private ArchiveContents? _contents;

    /// <summary>The row of the archive's root, whose children are its top-level rows.</summary>
    private ArchiveNode? _root;

    /// <summary>Each entry's row, so the entries a search finds come back as the rows that show them.</summary>
    private readonly Dictionary<ArchiveEntryNode, ArchiveNode> _rowOf = [];

    public CompressedViewModel(string path, IShellServices shell, IVirtualFileSystem vfs)
    {
        _shell = shell;
        _archive = new ArchiveFile(path, vfs);
        _signer = new ArchiveSignatureService(vfs);
        _encryptor = shell.DiscoverImplementations<IArchiveEncryptor>()
            .Select(t => { try { return Activator.CreateInstance(t) as IArchiveEncryptor; } catch { return null; } })
            .FirstOrDefault(e => e is not null);
        ArchivePath = path;
        FileName = string.IsNullOrEmpty(path) ? Str.Get("Compressed.Page.Title") : vfs.GetDisplayName(path);
        Loaded = LoadAsync();
    }

    /// <summary>The archive's first reading — awaited by tests; not part of the UI flow.</summary>
    public Task Loaded { get; }

    // ── Loading ────────────────────────────────────────────────────────────────

    private async Task LoadAsync()
    {
        // Every action that reaches here rewrites the archive (add, recompress), so the tree is rebuilt from scratch — the search's
        // rows would be entries that no longer exist.
        ClearSearch();

        VisibleRows.Clear();
        _rowOf.Clear();
        _root = null;
        _contents = null;

        try { _contents = await _archive.ReadAsync(); }
        catch (Exception ex) { StatusText = Str.Format("Compressed.Status.ReadFailedFormat", ex.Message); }

        if (_contents is not { } contents)
        {
            IsRecognised = false;
            Format = Str.Get("Compressed.Meta.FormatUnknown");
            if (string.IsNullOrEmpty(StatusText)) StatusText = Str.Get("Compressed.Status.Unrecognised");
            return;
        }

        IsRecognised = true;
        Format = contents.Format;
        CanModify = contents.CanModify;
        CanEncrypt = contents.CanEncrypt;

        EntryCountText = contents.FileCount == 1
            ? Str.Format("Compressed.Meta.FileCountOne", contents.FileCount)
            : Str.Format("Compressed.Meta.FileCountFormat", contents.FileCount);
        TotalSizeText = ArchiveEntryNode.SizeText(contents.TotalSize);
        CompressedSizeText = ArchiveEntryNode.SizeText(contents.CompressedSize);
        RatioText = contents.SavedPercent is { } saved ? Str.Format("Compressed.Meta.RatioFormat", saved) : "—";
        EncryptionText = contents.IsEncrypted ? Str.Get("Compressed.Meta.Encrypted") : Str.Get("Compressed.Meta.NotEncrypted");
        HasSignature = await _signer.HasSignatureAsync(ArchivePath);
        SignatureText = HasSignature ? Str.Get("Compressed.Signature.SignedUnchecked") : Str.Get("Compressed.Signature.Unsigned");
        Comment = contents.Comment;
        HasComment = contents.Comment is not null;

        _root = ArchiveNode.Mirror(contents.Root, _rowOf);
        // The first level opened, for an immediately useful view — unless there are so many folders that it would bury the files.
        foreach (var child in _root.Children) child.IsExpanded = child.IsFolder && _root.Children.Count <= 12;
        RebuildVisibleRows();
    }

    private void RebuildVisibleRows()
    {
        VisibleRows.Clear();
        if (_root is null) return;

        void Walk(ArchiveNode node)
        {
            foreach (var child in node.Children)
            {
                // An active "?" search narrows this to the hits and the folders on the way to them.
                if (_searchVisible is not null && !_searchVisible.Contains(child)) continue;
                VisibleRows.Add(child);
                if (child.IsFolder && child.IsExpanded) Walk(child);
            }
        }

        Walk(_root);
    }

    // ── Row interaction ──────────────────────────────────────────────────────────

    /// <summary>Opens or closes a folder; opens a file inside the archive in its own viewer.</summary>
    [RelayCommand]
    private void ActivateRow(ArchiveNode? node)
    {
        if (node is null) return;
        if (node.IsFolder)
        {
            node.IsExpanded = !node.IsExpanded;
            RebuildVisibleRows();
            return;
        }
        // The shell routes the inner file through the VFS-aware opener.
        _shell.HandleObject(_archive.EntryPath(node.ArchivePath));
    }

    // ── Action bar ───────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(IsRecognised))]
    private async Task Extract()
    {
        var dest = await _shell.PickFolderAsync(Path.GetDirectoryName(ArchivePath));
        if (string.IsNullOrEmpty(dest)) return;
        if (await RunBusyAsync(Str.Get("Compressed.Status.Extracting"), () => _archive.ExtractAllAsync(dest)))
            StatusText = Str.Format("Compressed.Status.ExtractedFormat", dest);
    }

    [RelayCommand(CanExecute = nameof(CanModify))]
    private async Task AddFile()
    {
        var source = await _shell.PickOpenFileAsync(null, Path.GetDirectoryName(ArchivePath));
        if (string.IsNullOrEmpty(source)) return;
        await AddSourcesAsync([source]);
    }

    [RelayCommand(CanExecute = nameof(IsRecognised))]
    private async Task Test()
    {
        ArchiveContents? contents = null;
        try { contents = await _archive.ReadAsync(); }
        catch (Exception ex) { StatusText = ex.Message; return; }
        if (contents is null) { StatusText = Str.Get("Compressed.Status.NothingToTest"); return; }

        ArchiveIntegrity integrity = default;
        if (!await RunBusyAsync(Str.Get("Compressed.Status.Testing"), async () => integrity = await _archive.CheckAsync(contents))) return;
        StatusText = integrity.Failed > 0 ? Str.Format("Compressed.Status.TestFailedFormat", integrity.Failed, integrity.Total)
            : integrity.Readable == 1 ? Str.Format("Compressed.Status.TestPassedOne", integrity.Readable)
            : Str.Format("Compressed.Status.TestPassedFormat", integrity.Readable);
    }

    [RelayCommand(CanExecute = nameof(IsRecognised))]
    private async Task Sign()
    {
        var path = ArchivePath;
        string fingerprint = string.Empty;
        if (!await RunBusyAsync(Str.Get("Compressed.Status.Signing"), async () => fingerprint = await _signer.SignAsync(path))) return;
        HasSignature = true;
        SignatureText = Str.Format("Compressed.Signature.SignedFormat", fingerprint);
        StatusText = Str.Get("Compressed.Status.Signed");
    }

    [RelayCommand(CanExecute = nameof(CanVerify))]
    private async Task Verify()
    {
        var path = ArchivePath;
        if (!await _signer.HasSignatureAsync(path))
        {
            SignatureText = Str.Get("Compressed.Signature.Unsigned");
            StatusText = Str.Get("Compressed.Status.NoSignature");
            return;
        }

        (bool Valid, string? Fingerprint) result = default;
        if (!await RunBusyAsync(Str.Get("Compressed.Status.Verifying"), async () => result = await _signer.VerifyAsync(path))) return;
        SignatureText = result.Valid ? Str.Format("Compressed.Signature.VerifiedFormat", result.Fingerprint) : Str.Get("Compressed.Signature.Invalid");
        StatusText = result.Valid ? Str.Get("Compressed.Status.SignatureMatches") : Str.Get("Compressed.Status.SignatureMismatch");
    }

    // ── Recompress / Convert / Encrypt / Decrypt ──────────────────────────────────

    private bool CanConvert => IsRecognised && ConvertTargets().Count > 0;
    private bool CanEncryptArchive => IsRecognised && _encryptor is { } e && e.CanEncrypt(ArchivePath);
    private bool CanDecryptArchive => _encryptor is { } e && e.CanEncrypt(ArchivePath);
    private bool CanVerify => IsRecognised && HasSignature;

    // Recompress applies a compression level — meaningless for an uncompressed tar.
    private bool CanRecompress => IsRecognised && _archive.CanRecompress;

    [RelayCommand(CanExecute = nameof(CanRecompress))]
    private void Recompress()
    {
        // Each option carries its compression level as its value, so the pick is read from that id and the label is only ever shown.
        ChoiceOption[] levels =
        [
            new(Str.Get("Compressed.Recompress.Store"), "0", "0"),
            new(Str.Get("Compressed.Recompress.Fast"), "3", "3"),
            new(Str.Get("Compressed.Recompress.Optimal"), "6", "6"),
            new(Str.Get("Compressed.Recompress.Smallest"), "9", "9"),
        ];
        ShowChoice(Str.Get("Compressed.Recompress.Title"), levels, async value =>
        {
            var picked = levels.FirstOrDefault(o => o.Value == value);
            if (picked is null) return;
            var level = int.Parse(picked.Value, CultureInfo.InvariantCulture);
            if (!await RunBusyAsync(Str.Get("Compressed.Status.Recompressing"), () => _archive.RecompressAsync(level))) return;
            await LoadAsync();
            StatusText = Str.Format("Compressed.Status.RecompressedFormat", picked.Label);
        });
    }

    [RelayCommand(CanExecute = nameof(CanConvert))]
    private void Convert() => ShowChoice(Str.Get("Compressed.Convert.Title"),
        ConvertTargets().Select(f => new ChoiceOption(f, f, IconForFormat(f))), async format =>
    {
        var stem = Str.Format("Compressed.Convert.FileNameFormat", _archive.Stem, format.Replace('.', '_'));
        string dest = string.Empty;
        if (await RunBusyAsync(Str.Format("Compressed.Status.ConvertingFormat", format), async () => dest = await _archive.ConvertAsync(format, stem)))
            StatusText = Str.Format("Compressed.Status.ConvertedFormat", Path.GetFileName(dest));
    }, asGrid: true);

    [RelayCommand(CanExecute = nameof(CanEncryptArchive))]
    private void Encrypt() => ShowPassword(Str.Get("Compressed.Encrypt.Title"), async password =>
    {
        var stem = Str.Format("Compressed.Encrypt.FileNameFormat", _archive.Stem);
        string dest = string.Empty;
        if (await RunBusyAsync(Str.Get("Compressed.Status.Encrypting"),
                async () => dest = await _archive.EncryptAsync(_encryptor!, password, stem)))
            StatusText = Str.Format("Compressed.Status.EncryptedFormat", Path.GetFileName(dest));
    });

    [RelayCommand(CanExecute = nameof(CanDecryptArchive))]
    private void Decrypt() => ShowPassword(Str.Get("Compressed.Decrypt.Title"), async password =>
    {
        var stem = Str.Format("Compressed.Decrypt.FileNameFormat", _archive.Stem);
        string dest = string.Empty;
        // A wrong password is the likely failure, so it is said as that rather than as the codec's own message.
        StatusText = await RunBusyAsync(Str.Get("Compressed.Status.Decrypting"),
                async () => dest = await _archive.DecryptAsync(_encryptor!, password, stem))
            ? Str.Format("Compressed.Status.DecryptedFormat", Path.GetFileName(dest))
            : Str.Get("Compressed.Status.DecryptFailed");
    });

    private IReadOnlyList<string> ConvertTargets() => _archive.ConvertTargets(_contents?.FileCount ?? 0);

    /// <summary>The short type badge shown on a format button (the codec after the last dot): tar.zst → ZST.</summary>
    private static string IconForFormat(string format) => format.Split('.')[^1].ToUpperInvariant();

    // ── Overlay plumbing ───────────────────────────────────────────────────────

    private void ShowChoice(string title, IEnumerable<ChoiceOption> options, Func<string, Task> action, bool asGrid = false)
    {
        ChoiceTitle = title;
        ChoiceOptions.Clear();
        foreach (var o in options) ChoiceOptions.Add(o);
        if (ChoiceOptions.Count == 0) { StatusText = Str.Get("Compressed.Status.NoOptions"); return; }
        ChoiceAsGrid = asGrid;
        ChoiceAsList = !asGrid;
        _choiceAction = action;
        ChoiceVisible = true;
    }

    [RelayCommand]
    private async Task PickChoice(string option)
    {
        ChoiceVisible = false;
        var action = _choiceAction; _choiceAction = null;
        if (action is not null) await action(option);
    }

    [RelayCommand]
    private void CancelChoice() { ChoiceVisible = false; _choiceAction = null; }

    private void ShowPassword(string title, Func<string, Task> action)
    {
        PasswordTitle = title;
        Password = string.Empty;
        _passwordAction = action;
        PasswordVisible = true;
    }

    /// <summary>Runs the action the password overlay was raised for with what was typed — an empty password is not one, and runs
    /// nothing.</summary>
    [RelayCommand]
    private async Task SubmitPassword()
    {
        var password = Password;
        Password = string.Empty;
        PasswordVisible = false;
        var action = _passwordAction; _passwordAction = null;
        if (action is not null && !string.IsNullOrEmpty(password)) await action(password);
    }

    [RelayCommand]
    private void CancelPassword()
    {
        Password = string.Empty;
        PasswordVisible = false;
        _passwordAction = null;
    }

    /// <summary>Adds the files among <paramref name="sources"/> to the archive — the Add file button's pick, or files dropped on the
    /// page — and reads it again; a format that cannot be added to says so.</summary>
    public async Task AddSourcesAsync(IReadOnlyList<string> sources)
    {
        if (!CanModify) { StatusText = Str.Get("Compressed.Status.ReadOnly"); return; }
        var files = await _archive.FilesToAddAsync(sources);
        if (files.Count == 0) return;
        if (!await RunBusyAsync(Str.Get("Compressed.Status.Adding"), () => _archive.AddAsync(files))) return;
        await LoadAsync();
        StatusText = files.Count == 1
            ? Str.Format("Compressed.Status.AddedOne", files.Count)
            : Str.Format("Compressed.Status.AddedFormat", files.Count);
    }

    /// <summary>Runs <paramref name="work"/> off the UI thread with the page busy and <paramref name="status"/> shown. A failure is
    /// shown in its place, and answered false, so what follows the work does not claim it was done.</summary>
    private async Task<bool> RunBusyAsync(string status, Func<Task> work)
    {
        IsBusy = true;
        StatusText = status;
        try
        {
            await Task.Run(work);
            return true;
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
            return false;
        }
        finally { IsBusy = false; }
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────────

    public string GetContext()
    {
        if (!IsRecognised)
            return $"Compressed archive '{FileName}' — unrecognised format"
                 + (string.IsNullOrEmpty(StatusText) ? "." : $" ({StatusText}).");

        var sb = new StringBuilder();
        sb.Append($"Compressed archive '{FileName}' ({Format}) — {EntryCountText}, {TotalSizeText} uncompressed");
        if (!string.IsNullOrEmpty(CompressedSizeText)) sb.Append($" / {CompressedSizeText} compressed");
        if (!string.IsNullOrEmpty(RatioText) && RatioText != "—") sb.Append($" ({RatioText})");
        sb.Append($". {EncryptionText}; {SignatureText}.");
        if (HasComment) sb.Append($" Comment: \"{Comment}\".");

        // The top-level entries, capped so a huge archive does not flood the prompt.
        var outline = _contents?.Outline(cap: 20) ?? string.Empty;
        if (outline.Length > 0) sb.Append($"\nTop-level entries:\n{outline}");
        sb.Append("\n(Use list_entries for the full manifest, read_entry to read one entry's text, "
                + "or test_archive to check integrity.)");
        return sb.ToString();
    }

    /// <summary>The archive file path — the scope this page's tools act within (aspect-4 disambiguation).</summary>
    public string? GetSecurityContext() => string.IsNullOrEmpty(ArchivePath) ? null : ArchivePath;

    /// <summary>The archive this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(ArchivePath);

    public IReadOnlyList<IClientTool> GetClientTools() => CompressedTools.For(_archive, () => IsRecognised);
}

/// <summary>One option in the choice overlay: an icon badge over a label; <see cref="Value"/> is passed to the picked action.</summary>
public sealed record ChoiceOption(string Label, string Value, string Icon);
