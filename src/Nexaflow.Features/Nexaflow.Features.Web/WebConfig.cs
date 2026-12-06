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

    [ConfigDisplayName("Web.Config.Web.HomePage")]
    public string HomePage { get; set; } = DefaultHomePage;

    /// <summary>
    /// The home page as an address the browser can go to: the one set, when it is a web or file address, and otherwise
    /// <see cref="DefaultHomePage"/> — a mistyped setting opens Google rather than nothing.
    /// </summary>
    public Uri HomePageAddress()
        => Uri.TryCreate(HomePage.Trim(), UriKind.Absolute, out var set)
           && (set.Scheme == Uri.UriSchemeHttp || set.Scheme == Uri.UriSchemeHttps || set.IsFile)
            ? set
            : new Uri(DefaultHomePage);
}
