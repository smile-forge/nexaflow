using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Shell.Lifetime;
using Nexaflow.Visuals.Avalonia.Text.Printing;

namespace Nexaflow.Shell.Services;

/// <summary>Printing for the session, which has no window of its own: each print is asked of the window in front, whose print dialog
/// it is.</summary>
internal sealed class ForemostWindowPrinting(ShellLifetime lifetime) : IPrinting
{
    public Task<PrintOutcome> PrintAsync(IPrintable work, CancellationToken ct)
        => new AvaloniaPrinting(lifetime.DialogOwner).PrintAsync(work, ct);
}
