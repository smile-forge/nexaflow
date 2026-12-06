using Nexaflow.Features.Common;
using Nexaflow.Features.Web.Model;

namespace Nexaflow.Features.Web;

/// <summary>
/// Opens a web address typed alone in the AI bar — <c>https://…</c> or <c>http://…</c> — in a Web tab, rather than asking the
/// assistant about it. Anything else, an address in a sentence included, is the assistant's: only the whole input being one
/// address with its scheme written out says "go there" beyond doubt.
/// </summary>
public sealed class WebAddressQueryHandler(IShellServices shell) : IQueryHandler
{
    public string Description => "Opens a web address typed on its own (https://… or http://…) in a Web tab.";

    public float CanProcess(string input, bool prefixed, IPageViewModel? pageVm = null)
        => WebAddresses.FromTyped(input) is null ? 0f : 1f;

    public async Task<string?> ProcessAsync(string input, bool prefixed, IPageViewModel? pageVm = null)
    {
        if (WebAddresses.FromTyped(input) is not { } address) return null;

        await shell.RunOnUiAsync(() =>
            shell.OpenTab(HtmlTabRegistration.StaticPageKind, new() { ["path"] = address.AbsoluteUri })).ConfigureAwait(false);

        // Silent: the tab is the answer, and a reply repeating the address would be noise beside it.
        return null;
    }
}
