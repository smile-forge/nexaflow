using System;
using System.Threading;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What the engine tells whatever shows its content, and where: on the thread that shows it, whatever thread found it out.
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>
    /// What changed about the content as it is shown — laid again, the caret moved or taken, the view moved, a place to bring onto a screen
    /// — told to whatever shows it, always on the thread that shows it.
    /// </summary>
    public event EventHandler<ContentChanges>? Changed;

    /// <summary>
    /// The thread whatever shows the content runs on, as its toolkit posts work there: what a slower reading, a longer document or bound
    /// content says on a thread of its own is followed up there, never in the middle of what runs there now. Null for content read or laid
    /// where nothing shows it, which is laid once and never again after the fact.
    /// </summary>
    private readonly SynchronizationContext? _home;

    private void Tell(ContentChanged what) => Changed?.Invoke(this, new ContentChanges(what));

    private void Tell(ContentChanges changes) => Changed?.Invoke(this, changes);

    /// <summary>
    /// Whether this shows content it keeps laid — shown (<see cref="Show"/>) — rather than laying something off screen once,
    /// which nothing follows up.
    /// </summary>
    private bool _shows;

    /// <summary>Runs <paramref name="then"/> later on the engine's own thread (<see cref="_home"/>).</summary>
    private void AtHome(Action then)
    {
        if (_shows) _home?.Post(static state => ((Action)state!)(), then);
    }

    /// <summary>More of a long document is ready to lay — the reader came near what was not laid, or more of it was read: laid now, keeping what is.</summary>
    private void Grown()
    {
        // The grow asked for is being done: a reader moving on asks for the next, laid whole or a unit at a time.
        Interlocked.Exchange(ref _growing, 0);
        Relay();
        Tell(ContentChanged.Laid | ContentChanged.Drawn);
    }

    /// <summary>A slower reading landed: what it was asked for by is laid again with it, and whatever shows the content told.</summary>
    private void Relanded()
    {
        RelayLanded();
        Tell(ContentChanged.Reread | ContentChanged.Laid | ContentChanged.Drawn);
    }
}
