namespace Nexaflow.Features.Common;

/// <summary>
/// A page that reads what it shows only once it is used, so a tab restored behind others costs nothing until it is looked at.
/// Whatever uses the page starts the read: its view when it is shown, and the assistant when it works on the page without one — a
/// file's own page made for a run, or a page pinned to a conversation.
/// </summary>
public interface ILoadsWhenUsed
{
    /// <summary>Starts reading what the page shows, once: every call after the first answers the same read.</summary>
    Task EnsureLoadedAsync();
}
