using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Email.Model;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Features.Email.ViewModels;

/// <summary>Which body representation the reading pane shows.</summary>
internal enum EmailBodyView { Rendered, PlainText, HtmlSource }

/// <summary>
/// The Email viewer page: an envelope header (essential fields always visible, the full raw header list behind an expander), the body —
/// rendered, as plain text, or as its HTML source — and the attachment strip, over the <see cref="EmailMessage"/> it reads through the VFS,
/// so a <c>.eml</c> inside an archive opens too. Attachments open in their own viewer via <see cref="IShellServices.HandleObject"/>.
/// </summary>
internal sealed partial class EmailViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;
    private readonly string _path;

    /// <summary>The runtime's file system the message is read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    private EmailMessage? _message;
    private bool _disposed;
    private bool _read;

    [ObservableProperty] private string? _from;
    [ObservableProperty] private string? _to;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCc))]
    private string? _cc;

    [ObservableProperty] private string? _subject;
    [ObservableProperty] private string? _dateText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    /// <summary>The pictures the rendered body shows: its inline parts, written out beside it, read through the file system.</summary>
    [ObservableProperty] private IContentPictures? _markdownPictures;

    /// <summary>What the rendered body is drawn from: markdown, or the language <see cref="RenderedLanguage"/> names.</summary>
    [ObservableProperty] private string _renderedMarkdown = string.Empty;

    /// <summary>
    /// The name of the language <see cref="RenderedMarkdown"/> is written in: markdown, or RTF for a message kept as rich text.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRichText))]
    private string _renderedLanguage = ContentLanguages.MarkdownLanguage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlainText))]
    private string _plainText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHtmlBody))]
    private string _htmlSource = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInlineImages))]
    private int _inlineImageCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRenderedView))]
    [NotifyPropertyChangedFor(nameof(IsPlainTextView))]
    [NotifyPropertyChangedFor(nameof(IsHtmlSourceView))]
    private EmailBodyView _bodyView = EmailBodyView.Rendered;

    [ObservableProperty] private bool _headersExpanded;

    public ObservableCollection<EmailHeaderItem> AllHeaders { get; } = [];
    public ObservableCollection<EmailAttachmentItem> Attachments { get; } = [];

    /// <summary>This tab's zoom over the shell's text size, which the body is drawn at.</summary>
    public TextZoom Zoom { get; } = new();

    public bool IsRenderedView   => BodyView == EmailBodyView.Rendered;
    public bool IsPlainTextView  => BodyView == EmailBodyView.PlainText;
    public bool IsHtmlSourceView => BodyView == EmailBodyView.HtmlSource;

    public bool HasHtmlBody     => HtmlSource.Length > 0;
    public bool HasPlainText    => PlainText.Length > 0;
    public bool HasAttachments  => Attachments.Count > 0;
    public bool HasCc           => !string.IsNullOrEmpty(Cc);
    public bool HasError        => ErrorMessage is not null;
    public bool HasInlineImages => InlineImageCount > 0;

    /// <summary>Whether the body is drawn as the rich text it was written as, rather than as markdown made from HTML or plain text.</summary>
    public bool IsRichText => RenderedLanguage != ContentLanguages.MarkdownLanguage;

    public EmailViewModel(string path, IShellServices shell, IVirtualFileSystem vfs)
    {
        _path  = path;
        _shell = shell;
        _vfs   = vfs;
        Loaded = LoadAsync();
    }

    /// <summary>The message read and the page filled from it, or the reason it could not be. Started by the constructor,
    /// because the file may be on a location, where reading it is a round trip nothing should wait for.</summary>
    public Task Loaded { get; }

    private async Task LoadAsync()
    {
        try
        {
            var message = await EmailMessage.ReadAsync(_vfs, _path);
            if (_disposed)
            {
                // The tab closed while the message was read: what it wrote out goes with it.
                message.Dispose();
                return;
            }

            _message = message;
            var document = message.Document;

            From = document.From;
            To = document.To;
            Cc = document.Cc;
            Subject = document.Subject;
            DateText = message.DateText;
            PlainText = message.PlainText;
            HtmlSource = message.HtmlSource;

            foreach (var header in document.Headers) AllHeaders.Add(new EmailHeaderItem(header.Field, header.Value));

            // The pictures before the text: the rendered body lays out as its text arrives, and its inline pictures are read from them.
            MarkdownPictures = message.Pictures;
            RenderedLanguage = message.RenderedLanguage;
            RenderedMarkdown = message.RenderedText;

            foreach (var attachment in message.Attachments) Attachments.Add(new EmailAttachmentItem(attachment));
            InlineImageCount = message.InlineImageCount;
            OnPropertyChanged(nameof(HasAttachments));
        }
        catch (Exception ex)
        {
            ErrorMessage = Str.Format("Email.Status.OpenFailedFormat", ex.Message);
        }

        _read = true;
        OnPropertyChanged(nameof(IsContextReady));
    }

    // ── Commands ─────────────────────────────────────────────────────────────

    /// <summary>Opens an attachment in its own default viewer via the shell — the same path a double-click
    /// takes anywhere else. The attachment resolves as a VFS entry inside this email.</summary>
    [RelayCommand]
    private void OpenAttachment(EmailAttachmentItem? item)
    {
        if (item is not null) TryOpenAttachment(item);
    }

    /// <summary>Hands the attachment to the shell; says so on screen, and returns false, where nothing opens it.</summary>
    private bool TryOpenAttachment(EmailAttachmentItem item)
    {
        var virtualPath = Path.Combine(_path, item.EntryName);
        if (_shell.HandleObject(virtualPath)) return true;
        _shell.ShowError(Str.Format("Email.Error.OpenAttachmentFailedFormat", item.DisplayName));
        return false;
    }

    /// <summary>Full-fidelity view: writes the HTML body (with inline images) to a temp file and opens it in
    /// the shell's browser tab.</summary>
    [RelayCommand]
    private void OpenInBrowser() => TryOpenInBrowser();

    /// <summary>Writes the body out and hands it to the shell; says so on screen, and returns false, where that fails.</summary>
    private bool TryOpenInBrowser()
    {
        if (_message is null) return false;
        try { return _shell.HandleObject(_message.ExportForBrowser()); }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Email.Error.OpenInBrowserFailedFormat", ex.Message));
            return false;
        }
    }

    [RelayCommand] private void ShowRendered()   => ShowBody(EmailBodyView.Rendered);
    [RelayCommand] private void ShowPlainText()  => ShowBody(EmailBodyView.PlainText);
    [RelayCommand] private void ShowHtmlSource() => ShowBody(EmailBodyView.HtmlSource);
    [RelayCommand] private void ToggleHeaders()  => HeadersExpanded = !HeadersExpanded;

    // ── IPageViewModel ─────────────────────────────────────────────────────────

    /// <summary>False until the message is read — or found unreadable — so the model is never told of an email with nothing in it yet.</summary>
    public bool IsContextReady => _read;

    public string GetContext()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Viewing an email message.");
        if (Subject is not null) sb.AppendLine($"Subject: {Subject}");
        if (From is not null) sb.AppendLine($"From: {From}");
        if (To is not null) sb.AppendLine($"To: {To}");
        if (Cc is not null) sb.AppendLine($"Cc: {Cc}");
        if (DateText is not null) sb.AppendLine($"Date: {DateText}");
        if (Attachments.Count > 0)
            sb.AppendLine($"Attachments ({Attachments.Count}): {string.Join(", ", Attachments.Select(a => a.DisplayName))}");

        var body = _message?.ReadableBody ?? string.Empty;
        if (body.Length > 0)
        {
            sb.AppendLine("Body:");
            sb.AppendLine(body.Length > 4000 ? body[..4000] + "…" : body);
        }
        return sb.ToString();
    }

    public string? GetAiSystemPromptGuidance() =>
        "The user is reading an email. You can summarise it, draft a reply, or explain its attachments. " +
        "You cannot send mail from here.";

    /// <summary>The email file's path — the scope these read-only tools act within, and what
    /// distinguishes two email tabs pinned together as AI context.</summary>
    public string? GetSecurityContext() => _path;

    /// <summary>The message this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(_path);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // The Email viewer is deliberately read-only: no send / reply / forward. The reads are what the context text
        // couldn't carry (the full uncapped body, the HTML source, the attachment list, a text attachment's contents) and
        // run on their own; choosing the body view is the page's own state. Opening an attachment or the message in the
        // shell starts something outside the page, so those two are put to the user first.
        new DelegateClientTool(
            "read_email",
            "Return the full email — every header plus the complete body text, without the length cap the "
            + "ambient context applies. Use this to read the whole message. part 'html_source' gives the HTML "
            + "body as written instead (the source the HTML source view shows).",
              [new ClientToolParameter("part", "'message' (default) for the headers and body text, or 'html_source' for the HTML body as written.",
                                       Required: false, Choices: ["message", "html_source"])],
              ToolSafety.SafeOperation,
              (args, _) => Task.FromResult(ReadEmail(ToolArgs.Str(args, "part")))),

        new DelegateClientTool(
            "list_attachments",
            "List the message's attachments — each file's name, content type and size — plus how many inline "
          + "images are embedded in the body.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (_message is not { } message) return Task.FromResult(ToolResult.Error("No email is loaded."));
                if (message.Attachments.Count == 0 && message.InlineImageCount == 0)
                    return Task.FromResult(ToolResult.Ok("no attachments", "This email has no attachments."));
                return Task.FromResult(ToolResult.Ok($"{message.Attachments.Count} attachment(s)", message.AttachmentListing()));
            }),

        new DelegateClientTool(
            "read_attachment",
            "Return a text attachment's contents by name (as listed by list_attachments). Text parts only — "
          + "binary attachments (images, PDFs, Office files) and very large files are refused; open those in "
          + "their own viewer instead.",
            [new ClientToolParameter("name", "The attachment's file name, e.g. \"notes.txt\".")],
            ToolSafety.SafeOperation,
            (args, _) => Task.FromResult(ReadAttachment(ToolArgs.Str(args, "name", "file", "filename", "attachment")))),

                    .. ShowAndOpenTools(),
    ];

    /// <summary>A text attachment's contents for the assistant, or why it is not given them.</summary>
    private ToolResult ReadAttachment(string? name)
    {
        if (_message is not { } message) return ToolResult.Error("No email is loaded.");
        if (string.IsNullOrEmpty(name)) return ToolResult.Error("No attachment 'name' provided.");
        if (message.Attachment(name) is not { } attachment) return ToolResult.Error($"No attachment named '{name}'.");

        if (!attachment.IsText)
            return ToolResult.Error($"'{attachment.DisplayName}' is {attachment.ContentType} — not text. Open it in its own viewer instead.");
        if (attachment.Size > EmailMessage.MaxReadableAttachmentBytes)
            return ToolResult.Error($"'{attachment.DisplayName}' is {SizeFormatter.FormatBytes(attachment.Size)} — too large to read inline "
                                  + $"(limit {SizeFormatter.FormatBytes(EmailMessage.MaxReadableAttachmentBytes)}).");

        return ToolResult.Ok($"read '{attachment.DisplayName}'", attachment.Text);
    }

    public void Dispose()
    {
        _disposed = true;
        _message?.Dispose();
        _message = null;
    }
}
