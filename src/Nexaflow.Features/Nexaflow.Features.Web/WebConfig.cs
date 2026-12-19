using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web;

/// <summary>
/// The Web tab's settings for a workspace, edited in its Configure page: the home page a Web tab opens on when it is given no
/// address — "/web" in the AI bar, or a Web button on the ribbon.
/// </summary>
[WorkspaceScopedConfig]
public sealed class WebConfig : IFeatureConfig
{
    /// <summary>The home page a workspace starts with.</summary>
    public const string DefaultHomePage = "https://www.google.com/";

    public string ConfigName   => "web";
    public string FriendlyName => Str.Get("Web.Config.Web");

    /// <summary>The search a workspace starts with: Google's, like its home page.</summary>
    public const string DefaultSearchAddress = "https://www.google.com/search?q=%s";

    [ConfigDisplayName("Web.Config.Web.HomePage")]
    public string HomePage { get; set; } = DefaultHomePage;

    /// <summary>Where words typed in a Web tab's address bar are searched for: a web address with <c>%s</c> where the words go.</summary>
    [ConfigDisplayName("Web.Config.Web.SearchAddress")]
    public string SearchAddress { get; set; } = DefaultSearchAddress;

    /// <summary>Whether the pages this workspace's Web tabs go to are kept, for the address bar to offer back (<c>WebHistory</c>).</summary>
    [ConfigDisplayName("Web.Config.Web.RecordHistory")]
    public bool RecordHistory { get; set; } = true;

    /// <summary>Where downloads go: a folder on this PC; empty, or not a full path, for Windows' Downloads.</summary>
    [ConfigDisplayName("Web.Config.Web.DownloadFolder")]
    public string DownloadFolder { get; set; } = string.Empty;

    /// <summary>Whether each download asks where to save it, rather than going straight to <see cref="DownloadFolder"/>.</summary>
    [ConfigDisplayName("Web.Config.Web.AskWhereToSave")]
    public bool AskWhereToSave { get; set; }

    /// <summary>The browser offers to save the passwords typed into pages, kept on this PC for the Windows account, and fills them in
    /// again. On by default.</summary>
    [ConfigDisplayName("Web.Config.Web.SavePasswords")]
    public bool SavePasswords { get; set; } = true;

    /// <summary>The folder downloads go to: the one set, when it is a full path, and otherwise <paramref name="downloads"/> — Windows' own.</summary>
    public string DownloadFolderPath(Func<string> downloads)
        => DownloadFolder.Trim() is { Length: > 0 } set && Path.IsPathFullyQualified(set) ? set : downloads();

    /// <summary>
    /// The home page as an address the browser can go to: the one set, when it is a web or file address, and otherwise
    /// <see cref="DefaultHomePage"/> — a mistyped setting opens Google rather than nothing.
    /// </summary>
    public Uri HomePageAddress()
        => Uri.TryCreate(HomePage.Trim(), UriKind.Absolute, out var set)
           && (set.Scheme == Uri.UriSchemeHttp || set.Scheme == Uri.UriSchemeHttps || set.IsFile)
            ? set
            : new Uri(DefaultHomePage);

    /// <summary>
    /// The address that searches for <paramref name="terms"/>: the search address set, its <c>%s</c> replaced by the terms, when it is a
    /// web address holding one; otherwise <see cref="DefaultSearchAddress"/>'s — a mistyped setting searches Google rather than nothing.
    /// </summary>
    public Uri SearchAddressFor(string terms)
    {
        var set      = SearchAddress.Trim();
        var template = set.Contains("%s", StringComparison.Ordinal)
                       && Uri.TryCreate(set.Replace("%s", "terms", StringComparison.Ordinal), UriKind.Absolute, out var probe)
                       && (probe.Scheme == Uri.UriSchemeHttp || probe.Scheme == Uri.UriSchemeHttps)
            ? set
            : DefaultSearchAddress;
        return new Uri(template.Replace("%s", Uri.EscapeDataString(terms), StringComparison.Ordinal));
    }
}
