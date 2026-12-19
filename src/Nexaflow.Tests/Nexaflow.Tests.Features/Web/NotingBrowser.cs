using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Web.Model;

namespace Nexaflow.Tests.Features.Web;

/// <summary>A browser that notes what it was asked to do.</summary>
internal sealed class NotingBrowser : ILiveWebPage
{
    public readonly List<string> Asked = [];

    public void Navigate(Uri address) => Asked.Add("go " + address.AbsoluteUri);
    public void GoBack()    => Asked.Add("back");
    public void GoForward() => Asked.Add("forward");
    public void Reload()    => Asked.Add("reload");

    public Task FindAsync(string term, bool matchCase)
    {
        Asked.Add(matchCase ? $"find {term} (case)" : $"find {term}");
        return Task.CompletedTask;
    }

    public void FindNext()     => Asked.Add("next");
    public void FindPrevious() => Asked.Add("previous");
    public void StopFinding()  => Asked.Add("stop finding");
    public void SetZoom(double factor) => Asked.Add($"zoom {factor:0.##}");
    public void Print()        => Asked.Add("print");
    public void ProceedPast(Uri address) => Asked.Add("proceed " + address.Host);

    /// <summary>The page's sound as it was set, heard or muted, kept apart from what was asked of the page.</summary>
    public readonly List<string> Sound = [];

    public void SetMuted(bool muted) => Sound.Add(muted ? "muted" : "heard");

    public Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    public Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct) => Task.FromResult<WebScrollInfo?>(null);
    public Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct) => Task.CompletedTask;
}
