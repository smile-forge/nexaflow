using System;
using System.Collections.Generic;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The ribbon a right-click opened at a place on the content, as the engine built it (<see cref="ContentEngine.RibbonAt"/>): the controls on
/// it, which whatever shows the content draws, and the way back for a control that is used.
/// </summary>
public sealed class ContentRibbon
{
    private readonly ContentEngine _engine;
    private readonly LayoutPoint? _at;

    /// <param name="at">Where it was opened — or null for one offered where the caret stands (<see cref="ContentEngine.RibbonAtCaret"/>).</param>
    internal ContentRibbon(ContentEngine engine, LayoutPoint? at, IReadOnlyList<MiniRibbonControl> controls)
    {
        _engine = engine;
        _at = at;
        Controls = controls;
    }

    /// <summary>The controls on it, in the order they stand.</summary>
    public IReadOnlyList<MiniRibbonControl> Controls { get; }

    /// <summary>
    /// A control of it used: the change <paramref name="made"/> makes, asked of the content as it stands where the ribbon was opened — or, for
    /// one offered at the caret, where the caret stands now.
    /// </summary>
    public void Use(Func<ContentEdit, ContentChange?> made)
    {
        if (_at is { } at) _engine.Used(at, made);
        else _engine.UsedAtCaret(made);
    }
}
