using System;
using System.Threading;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What the engine tells whatever shows its content, and where: on the thread it was made on, whatever thread found it out.
/// </summary>
public sealed partial class ContentEngine
{
    /// <summary>
    /// What changed about the content as it is shown — laid again, the caret moved or taken, the view moved, a place to bring onto a screen
    /// — told to whatever shows it, always on the thread the engine was made on.
    /// </summary>
    public event EventHandler<ContentChanges>? Changed;

    /// <summary>
    /// The thread the engine lays out on, as it posts work: what a slower reading, a longer document or bound content says on a thread of its
    /// own is followed up there, never in the middle of what runs there now. Null where nothing runs posted work — content read or laid off
    /// screen — which is laid once and never again after the fact.
    /// </summary>
    private readonly SynchronizationContext? _home = SynchronizationContext.Current;

    /// <summary>
    /// Where the engine's own follow-ups run: the thread whatever shows it is on, as that thread's host posts work there — said by the host,
    /// which knows it. Unsaid, the thread the engine was made on, where that posts work at all.
    /// </summary>
    public SynchronizationContext? Home
    {
        get => _home;
        init => _home = value;
    }

    private void Tell(ContentChanged what) => Changed?.Invoke(this, new ContentChanges(what));

    private void Tell(ContentChanges changes) => Changed?.Invoke(this, changes);

    /// <summary>
    /// Whether this shows content it keeps laid — started on a document (<see cref="Start"/>) — rather than laying something off screen once,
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
