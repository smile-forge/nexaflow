using System.Runtime.InteropServices;

using Microsoft.Web.WebView2.Core;

using Nexaflow.Features.Web.Model;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// A window a page asked WebView2 for, held while a Web tab is opened to be it. WebView2 is told at once that its own window is not
/// wanted, and waits — on a deferral — until a tab's browser takes the request over (<see cref="AdoptInto"/>) or it is declined.
/// </summary>
internal sealed class NewWebWindow : IWebWindowRequest
{
    private readonly CoreWebView2NewWindowRequestedEventArgs _args;
    private readonly CoreWebView2Deferral _deferral;
    private bool _settled;

    public NewWebWindow(CoreWebView2NewWindowRequestedEventArgs args)
    {
        _args     = args;
        _deferral = args.GetDeferral();
        args.Handled = true;
        Address = Uri.TryCreate(args.Uri, UriKind.Absolute, out var address) ? address : WebAddresses.Blank;
    }

    public Uri Address { get; }

    /// <summary>
    /// <paramref name="core"/> — a tab's browser, made and not yet gone anywhere — becomes the window: the page that asked holds it as
    /// its <c>window.opener</c> would, and it goes where that page sends it.
    /// </summary>
    public void AdoptInto(CoreWebView2 core)
    {
        if (_settled) return;
        _settled = true;
        try { _args.NewWindow = core; }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException)
        {
            // The page that asked went first, or the browser had already gone somewhere: there is no window to hand over.
        }
        finally { Complete(); }
    }

    public void Decline()
    {
        if (_settled) return;
        _settled = true;
        Complete();
    }

    private void Complete()
    {
        try { _deferral.Complete(); }
        catch (COMException) { /* the page that asked has gone */ }
    }
}
