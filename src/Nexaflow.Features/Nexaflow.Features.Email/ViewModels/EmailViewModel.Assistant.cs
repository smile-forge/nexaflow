using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.Email.ViewModels;

/// <summary>
/// What the assistant can do on the message beyond reading it: choose which of the three body views is on screen, as the toolbar's
/// buttons do, and open an attachment or the whole message in the shell — each of which starts something outside the page, so each is
/// put to the user first.
/// </summary>
internal sealed partial class EmailViewModel
{
    private const string ViewNames = "rendered, plain_text, html_source";

    private IReadOnlyList<IClientTool> ShowAndOpenTools() =>
    [
        new DelegateClientTool(
            "show_email_body",
            $"Show the message body in one of the three views the toolbar offers: {ViewNames}. The plain text and the HTML source are there only for a message that has them. "
          + "read_email gives the text itself.",
            [new ClientToolParameter("view", $"One of: {ViewNames}.", Choices: ["rendered", "plain_text", "html_source"])],
            ToolSafety.SafeOperation,
            (args, _) => ShowBodyViewAsync(ToolArgs.Str(args, "view", "mode"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "open_attachment",
            "Open one attachment (named as list_attachments names it) in a viewer of its own, as clicking its tile does. It is opened by whatever the shell opens that kind of "
          + "file with, so the user is asked first. read_attachment reads a text one without opening it.",
            [new ClientToolParameter("name", "The attachment's file name, e.g. \"notes.txt\".")],
            ToolSafety.RequiresApproval,
            (args, _) => OpenAttachmentAsync(ToolArgs.Str(args, "name", "file", "filename", "attachment"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "open_email_in_browser",
            "Open the message as the sender laid it out in the shell's browser tab, as Open in browser does. Writes the body to a temporary file to do so, so the user is asked first. "
          + "Only a message with an HTML body has it.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) => OpenInBrowserAsync()) { OnScreenOnly = true },
    ];

    private Task<ToolResult> ShowBodyViewAsync(string? view) => _shell.RunOnUiAsync(() =>
    {
        if (_message is null) return Task.FromResult(ToolResult.Error("No email is loaded."));
        var wanted = view?.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        EmailBodyView chosen;
        switch (wanted)
        {
            case "rendered": chosen = EmailBodyView.Rendered; break;
            case "plain_text" or "plain" or "text":
                if (!HasPlainText) return Task.FromResult(ToolResult.Error("This message has no plain-text part."));
                chosen = EmailBodyView.PlainText;
                break;
            case "html_source" or "html" or "source":
                if (!HasHtmlBody) return Task.FromResult(ToolResult.Error("This message has no HTML body."));
                chosen = EmailBodyView.HtmlSource;
                break;
            default: return Task.FromResult(ToolResult.Error($"Unknown view. Use one of: {ViewNames}."));
        }

        ShowBody(chosen);
        return Task.FromResult(ToolResult.Ok($"showing the {wanted} view", $"The {wanted!.Replace('_', ' ')} view of the message is on screen."));
    });

    private Task<ToolResult> OpenAttachmentAsync(string? name) => _shell.RunOnUiAsync(() =>
    {
        if (_message is null) return Task.FromResult(ToolResult.Error("No email is loaded."));
        if (string.IsNullOrEmpty(name)) return Task.FromResult(ToolResult.Error("No attachment 'name' provided."));
        var item = Attachments.FirstOrDefault(a => string.Equals(a.DisplayName, name, StringComparison.OrdinalIgnoreCase)
                                                || string.Equals(a.EntryName, name, StringComparison.OrdinalIgnoreCase));
        if (item is null) return Task.FromResult(ToolResult.Error($"No attachment named '{name}'. list_attachments names them."));

        return Task.FromResult(TryOpenAttachment(item)
            ? ToolResult.Ok($"opened {item.DisplayName}", $"Opened '{item.DisplayName}'.")
            : ToolResult.Error($"nothing opens {item.DisplayName}", $"Nothing the shell has opens '{item.DisplayName}'."));
    });

    private Task<ToolResult> OpenInBrowserAsync() => _shell.RunOnUiAsync(() =>
    {
        if (_message is null) return Task.FromResult(ToolResult.Error("No email is loaded."));
        if (!HasHtmlBody) return Task.FromResult(ToolResult.Error("This message has no HTML body to open in a browser."));

        return Task.FromResult(TryOpenInBrowser()
            ? ToolResult.Ok("opened in the browser", "Opened the message in the shell's browser tab.")
            : ToolResult.Error("could not open it in the browser"));
    });

    /// <summary>The whole message as text, or its HTML body as written — the source the HTML source view shows.</summary>
    private ToolResult ReadEmail(string? part)
    {
        if (_message is not { } message) return ToolResult.Error("No email is loaded.");
        if (string.Equals(part?.Trim(), "html_source", StringComparison.OrdinalIgnoreCase))
            return message.HasHtmlBody
                ? ToolResult.Ok($"read the HTML of '{message.Title}'", message.HtmlSource)
                : ToolResult.Error("This message has no HTML body.");
        return ToolResult.Ok($"read '{message.Title}'", message.FullText());
    }
}
