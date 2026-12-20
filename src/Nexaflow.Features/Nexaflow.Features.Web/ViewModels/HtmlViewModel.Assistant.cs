using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Web.Model;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>
/// What the assistant can do in the browser beyond looking: go to an address or step through the tab's history, find text in the page
/// through the person's own find bar, pin the page to the ribbon, and work the workspace's downloads. A tool that leaves for another
/// site, cancels a download, opens one as Nexaflow opens a file of its kind or changes the ribbon is approved first.
/// </summary>
public partial class HtmlViewModel
{
    /// <summary>How long a tool waits for the browser to say what it found: the search itself runs in the browser, and answers later.</summary>
    private static readonly TimeSpan FindAnswer = TimeSpan.FromSeconds(2);

    private IEnumerable<IClientTool> BrowsingTools() =>
    [
        new DelegateClientTool(
            "navigate_web_page",
            "Take this web tab to an address, or to a search for the words given, exactly as typing it in the address bar and pressing Enter does. "
          + "The page loads afterwards: call capture_web_page to see it.",
            [new ClientToolParameter("address", "A web address (https://example.com), or words to search for.")],
            ToolSafety.RequiresApproval,
            (args, _) => OnUiAsync(() =>
            {
                if (ToolArgs.Str(args, "address", "url", "query") is not { Length: > 0 } typed) return ToolResult.Error("Say which address, or what to search for.");
                if (Live is null || !WebViewAvailable) return ToolResult.Error("The web page can't be navigated right now.");
                return AddressBar.Go(typed)
                    ? ToolResult.Ok($"going to {typed}", $"The tab is going to '{AddressBar.Text}'.")
                    : ToolResult.Error("That reads as neither an address nor something to search for.");
            }),
            parallelizable: false) { OnScreenOnly = true },

        new DelegateClientTool(
            "web_page_history",
            "Step this web tab back or forward through the pages it has shown, or load the current page again (also what the 'reload' button of a page "
          + "that stopped working does).",
            [new ClientToolParameter("action", "\"back\", \"forward\" or \"reload\".", Choices: ["back", "forward", "reload"])],
            ToolSafety.SafeOperation,
            (args, _) => OnUiAsync(() =>
            {
                if (Live is null || !WebViewAvailable) return ToolResult.Error("The web page can't be navigated right now.");
                switch (ToolArgs.Str(args, "action", "direction")?.Trim().ToLowerInvariant())
                {
                    case "back" when CanGoBack:
                        GoBackCommand.Execute(null);
                        return ToolResult.Ok("went back", "The tab is going back to the page before this one.");
                    case "back":
                        return ToolResult.Error("There is no earlier page to go back to.");
                    case "forward" when CanGoForward:
                        GoForwardCommand.Execute(null);
                        return ToolResult.Ok("went forward", "The tab is going forward to the page it came back from.");
                    case "forward":
                        return ToolResult.Error("There is no later page to go forward to.");
                    case "reload":
                        if (IsCrashed) ReloadCrashedCommand.Execute(null);
                        else ReloadCommand.Execute(null);
                        return ToolResult.Ok("reloading", "The page is loading again.");
                    default:
                        return ToolResult.Error("'action' must be \"back\", \"forward\" or \"reload\".");
                }
            }),
            parallelizable: false) { OnScreenOnly = true },

        new DelegateClientTool(
            "find_in_web_page",
            "Find text in the page with the find bar the person sees: every match is highlighted on their screen, and the result says how many "
          + "there are and which is chosen. An empty 'text' clears the search. Step through the matches with step_web_page_find.",
            [
                new ClientToolParameter("text", "The text to find."),
                new ClientToolParameter("match_case", "true to match capital letters exactly (default false).", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            (args, _) => OnUiAsync(async () =>
            {
                if (Live is null || !WebViewAvailable) return ToolResult.Error("The web page can't be searched right now.");
                var text = ToolArgs.Str(args, "text", "term", "query") ?? string.Empty;
                var heard = await FindBar.FindAsync(text, ToolArgs.Bool(args, "match_case"), FindAnswer);
                return FindResult(heard, text);
            }),
            parallelizable: false) { OnScreenOnly = true },

        new DelegateClientTool(
            "step_web_page_find",
            "Choose the next or the previous match of the search find_in_web_page made, or close the find bar and clear the highlights.",
            [new ClientToolParameter("direction", "\"next\", \"previous\" or \"close\".", Choices: ["next", "previous", "close"])],
            ToolSafety.SafeOperation,
            (args, _) => OnUiAsync(async () =>
            {
                switch (ToolArgs.Str(args, "direction", "action")?.Trim().ToLowerInvariant())
                {
                    case "close":
                        FindBar.CloseCommand.Execute(null);
                        return ToolResult.Ok("closed the find bar", "The find bar is closed and the highlights are gone.");
                    case "next" or "previous":
                        if (FindBar.Matches == 0) return ToolResult.Error("There is nothing found to step through; search with find_in_web_page first.");
                        var heard = await FindBar.StepAsync(args["direction"]?.GetValue<string>()?.Trim().ToLowerInvariant() == "next", FindAnswer);
                        return FindResult(heard, FindBar.Text);
                    default:
                        return ToolResult.Error("'direction' must be \"next\", \"previous\" or \"close\".");
                }
            }),
            parallelizable: false,
            exemptFromRepeatGuard: true) { OnScreenOnly = true },

        new DelegateClientTool(
            "pin_web_page",
            "Pin the page showing to the ribbon, as a button that opens it in a Web tab. Changes the person's ribbon, so they are asked first. "
          + "Only a web page (http or https) can be pinned.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) => OnUiAsync(() =>
            {
                if (!PinToRibbonCommand.CanExecute(null)) return ToolResult.Error("Only a web page can be pinned; this tab shows none.");
                PinToRibbonCommand.Execute(null);
                return ToolResult.Ok("pinned the page", $"Pinned '{CurrentUrl}' to the ribbon.");
            }),
            parallelizable: false),

        new DelegateClientTool(
            "list_web_downloads",
            "List the files this workspace's web tabs have downloaded since it opened, latest first: each one's name, how it stands, where it is "
          + "saved and where it came from.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => OnUiAsync(() =>
            {
                if (Downloads is not { HasAny: true } downloads) return ToolResult.Ok("no downloads", "Nothing has been downloaded in this workspace.");
                var text = new StringBuilder();
                foreach (var download in downloads.Items)
                    text.AppendLine($"{download.FileName} - {download.State} ({download.Status}); saved at {download.Path}; from {download.Source}");
                return ToolResult.Ok($"{downloads.Items.Count} download(s)", text.ToString());
            })),

        new DelegateClientTool(
            "cancel_web_download",
            "Stop a download that is still coming in. The part that came is kept as the browser leaves it. Name it as list_web_downloads does.",
            [new ClientToolParameter("file_name", "The download's file name.")],
            ToolSafety.RequiresApproval,
            (args, _) => OnUiAsync(() => WithDownload(args, download =>
            {
                if (!download.IsRunning) return ToolResult.Error($"'{download.FileName}' is not coming in ({download.State}).");
                download.CancelCommand.Execute(null);
                return ToolResult.Ok($"cancelled {download.FileName}", $"The download of '{download.FileName}' is cancelled.");
            }))),

        new DelegateClientTool(
            "open_web_download",
            "Open a finished download as Nexaflow opens a file of its kind - a program is started if that is what it is, so the person is asked "
          + "first. Name it as list_web_downloads does.",
            [new ClientToolParameter("file_name", "The download's file name.")],
            ToolSafety.RequiresApproval,
            (args, _) => OnUiAsync(() => WithDownload(args, download =>
            {
                if (!download.IsDone) return ToolResult.Error($"'{download.FileName}' has not finished coming in ({download.State}).");
                download.OpenCommand.Execute(null);
                return ToolResult.Ok($"opened {download.FileName}", $"'{download.FileName}' is opened.");
            }))) { OnScreenOnly = true },

        new DelegateClientTool(
            "show_web_download_in_folder",
            "Open the folder a download was saved in, on the person's screen. Name it as list_web_downloads does.",
            [new ClientToolParameter("file_name", "The download's file name.")],
            ToolSafety.SafeOperation,
            (args, _) => OnUiAsync(() => WithDownload(args, download =>
            {
                download.ShowInFolderCommand.Execute(null);
                return ToolResult.Ok($"showing {download.FileName}'s folder", $"The folder holding '{download.FileName}' is open.");
            }))) { OnScreenOnly = true },
    ];

    private Task<ToolResult> OnUiAsync(Func<ToolResult> work) => _shell.RunOnUiAsync(() => Task.FromResult(work()));

    private Task<ToolResult> OnUiAsync(Func<Task<ToolResult>> work) => _shell.RunOnUiAsync(work);

    /// <summary>What a search stands at: how many matches and which is chosen, or that the browser did not say.</summary>
    private ToolResult FindResult(bool heard, string text)
    {
        if (text.Length == 0) return ToolResult.Ok("cleared the search", "The search is cleared.");
        if (!heard) return ToolResult.Error($"The browser did not say what it found for '{text}'; read the find bar's count again with step_web_page_find or search again.");
        return FindBar.Matches == 0
            ? ToolResult.Ok($"no matches for '{text}'", $"'{text}' is not on the page.")
            : ToolResult.Ok($"{FindBar.Matches} match(es) for '{text}'", $"'{text}' is found {FindBar.Matches} time(s) on the page; match {Math.Max(FindBar.Active, 1)} is chosen and highlighted.");
    }

    /// <summary>Runs <paramref name="act"/> on the download the arguments name — the only one, when none is named.</summary>
    private ToolResult WithDownload(JsonObject args, Func<WebDownload, ToolResult> act)
    {
        if (Downloads is not { HasAny: true } downloads) return ToolResult.Error("Nothing has been downloaded in this workspace.");
        var name  = ToolArgs.Str(args, "file_name", "name", "file");
        var named = downloads.Items.Where(download => name is null || string.Equals(download.FileName, name, StringComparison.OrdinalIgnoreCase)).ToList();
        return named.Count switch
        {
            1 => act(named[0]),
            0 => ToolResult.Error($"No download is named '{name}'. They are: {string.Join(", ", downloads.Items.Select(download => download.FileName))}."),
            _ => ToolResult.Error($"More than one download is named '{name}'; name which one is meant by the file name it was saved under."),
        };
    }
}
