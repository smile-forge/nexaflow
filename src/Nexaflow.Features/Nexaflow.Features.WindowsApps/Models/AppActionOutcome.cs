namespace Nexaflow.Features.WindowsApps.Models;

/// <summary>
/// What an operation on an installed app came to, in the words the page shows or the assistant is told: whether it worked, and the
/// status it left or the reason it failed. The page's buttons and the assistant's tools both run through the same operations, and
/// this is what those hand back.
/// </summary>
public readonly record struct AppActionOutcome(bool Success, string Message)
{
    /// <summary>An operation that did not run: another is under way, or this app has no Store operations to run.</summary>
    public static AppActionOutcome Unavailable { get; } =
        new(false, "That cannot run now: another operation on this app is under way, or its Store operations are not available.");
}
