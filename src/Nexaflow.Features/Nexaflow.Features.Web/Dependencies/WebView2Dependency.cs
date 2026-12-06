using Avalonia.Platform;

using Nexaflow.Features.Common.Dependencies;
using Nexaflow.Localization;

namespace Nexaflow.Features.Web.Dependencies;

/// <summary>
/// The Web tab's browser is Edge WebView2, so it needs the Evergreen WebView2 runtime.
/// <para>
/// A feature that comes to host the browser too declares this SAME id, and the registry merges the declarations into one
/// About row naming each. Such a declaration takes its name, its description and its download page from here: the merge keeps
/// whichever declaration it meets first, so drift between them would show up as a message that changes depending on assembly
/// load order.
/// </para>
/// </summary>
public sealed class WebView2Dependency : IExternalDependency
{
    /// <summary>The runtime's one id, whichever feature declares it — see the note above before changing it.</summary>
    public const string DependencyId = "webview2-runtime";

    /// <summary>Where the runtime is downloaded from: the About row's install link and the Web tab's fallback both send the reader here.</summary>
    public const string DownloadPage = "https://developer.microsoft.com/en-us/microsoft-edge/webview2/consumer/";

    public string Id          => DependencyId;
    public string DisplayName => "Microsoft Edge WebView2 Runtime";
    public string Description => Str.Get("Web.Runtime.Description");

    public ExternalDependencyKind Kind => ExternalDependencyKind.Required;

    public string? InstallUrl => DownloadPage;

    /// <summary>Asks whether the runtime is installed, and which, without starting a browser.</summary>
    public ExternalDependencyStatus Probe()
    {
        try
        {
            return WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebView2) is { IsInstalled: true, Version: { Length: > 0 } version }
                ? new ExternalDependencyStatus(ExternalDependencyState.Present, version)
                : new ExternalDependencyStatus(ExternalDependencyState.Missing);
        }
        catch (Exception)
        {
            // A machine missing what the probe itself loads cannot run the browser either.
            return new ExternalDependencyStatus(ExternalDependencyState.Missing);
        }
    }
}
