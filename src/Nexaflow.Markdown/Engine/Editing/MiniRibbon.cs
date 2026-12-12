using System;
using System.Collections.Generic;
using Nexaflow.Markdown.Layout;

using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Engine.Editing;

/// <summary>Something done at once, drawn as its picture where it has one and as its name where it has none.</summary>
/// <param name="Pressed">The change pressing it makes, given the content as it stands — or null for none.</param>
public sealed record MiniRibbonButton(string Id, string Name, Func<ContentEdit, ContentChange?> Pressed) : MiniRibbonControl(Id, Name)
{
    /// <summary>Its picture in a sixteen-by-sixteen box, made by the medium the content is laid in (<see cref="RibbonMarks"/>) and filled in the ink of whatever shows it — or null, to be named.</summary>
    public LayoutShape? Shape { get; init; }

    /// <summary>Whether it takes something away — drawn in the theme's colour for danger, as what takes something away is.</summary>
    public bool Warns { get; init; }

    /// <summary>Words written before its picture, where the picture says what it does only with them — "As" before a folder.</summary>
    public string? Caption { get; init; }

    /// <summary>Whether it can do nothing where it was offered — drawn faded, and not pressed, but still named to a reader hovering over it.</summary>
    public bool Disabled { get; init; }
}

/// <summary>
/// One of a set of options, the one the content says now picked out — drawn side by side where there are a few, as their colours
/// where they are colours, and behind a button opening them where there are more than a row holds.
/// </summary>
/// <param name="Options">Every option, in the order they are drawn.</param>
/// <param name="Chosen">The change choosing an option makes, given the content as it stands — or null for none.</param>
public sealed record MiniRibbonChoice(string Id, string Name, IReadOnlyList<MiniRibbonOption> Options,
                                      Func<ContentEdit, MiniRibbonOption, ContentChange?> Chosen) : MiniRibbonControl(Id, Name)
{
    /// <summary>The <see cref="MiniRibbonOption.Id"/> of the option the content says now, or null where it says none of them.</summary>
    public string? Current { get; init; }

    /// <summary>
    /// Its own picture, where the choice is one thing set in several ways — underlined, coloured — drawn on the button its options drop down
    /// from, over a bar in the colour now chosen where its options are colours; or null, to show the option now chosen.
    /// </summary>
    public LayoutShape? Shape { get; init; }

    /// <summary>Whether its options drop down from one button however few they are, as the ways a thing is underlined do.</summary>
    public bool Dropped { get; init; }
}

/// <summary>
/// One control of the mini ribbon a right-click opens, as the language owning what was right-clicked describes it — what it is
/// called, how it is drawn, and what the language does when it is used.
///
/// <para>
/// <strong>The language says what is offered and does it; the ribbon only draws.</strong> The engine finds the language whose part
/// the right-click landed on and asks it (<see cref="Markdown.IContentLanguage.Ribbon"/>). The ribbon knows how to draw each kind of
/// control and which value each kind hands back, and nothing about what any of them means. Using one hands the language's own
/// callback the edit as the content stands at that moment, since the ribbon stays open while the content changes under it, and the
/// change it answers is applied by the engine as every edit is.
/// </para>
/// </summary>
/// <param name="Id">What tells it from every other control on the ribbon, and the handle a journey finds it by.</param>
/// <param name="Name">What it is called where a reader reads it — hovering over it, or hearing the screen read.</param>
public abstract record MiniRibbonControl(string Id, string Name)
{
    /// <summary>
    /// The section of a toolbar it stands in — the font, the paragraph, what is put in — beside the others of its section and apart from the
    /// rest; null where it belongs to none. Sections stand in the order their first control is offered.
    /// </summary>
    public string? Group { get; init; }

    /// <summary>
    /// Whether it stands only on a toolbar beside the content (<see cref="ContentEngine.RibbonAtCaret"/>), not on the ribbon a right-click opens:
    /// a control used less often, which would crowd the few a reader reaches for where they clicked.
    /// </summary>
    public bool DockedOnly { get; init; }
}

/// <summary>
/// A value typed in or picked from a list of the usual ones — a box holding the value the content has now, which a value the
/// language accepts replaces, and beside it the list.
/// </summary>
/// <param name="Listed">The values offered in its list, in the order they are listed.</param>
/// <param name="Current">The value the content has now, as the box shows it.</param>
/// <param name="Entered">The change a value entered makes, given the content as it stands — or null for none.</param>
public sealed record MiniRibbonEntry(string Id, string Name, IReadOnlyList<string> Listed, string Current,
                                     Func<ContentEdit, string, ContentChange?> Entered) : MiniRibbonControl(Id, Name)
{
    /// <summary>
    /// Whether what is in the box is a value the language takes — asked before it is entered, so nothing it refuses ever reaches
    /// <see cref="Entered"/>. Anything, where it says nothing.
    /// </summary>
    public Func<string, bool>? Accepts { get; init; }

    /// <summary>Its picture, drawn before the box in place of its name — which a reader hovering over it is still told — or null, to be named.</summary>
    public LayoutShape? Shape { get; init; }
}

/// <summary>An option of a <see cref="MiniRibbonChoice"/>.</summary>
/// <param name="Id">What tells it from the choice's other options.</param>
/// <param name="Name">What it is called where a reader reads it.</param>
public sealed record MiniRibbonOption(string Id, string Name)
{
    /// <summary>What it is drawn as where a picture says it better than a word, in the box a button gives a picture — or null.</summary>
    public LayoutShape? Shape { get; init; }

    /// <summary>The colour it is, where the option is itself a colour — drawn as a swatch of it, and as nothing where it is clear.</summary>
    public LayoutColor? Shade { get; init; }

    /// <summary>The few letters it is drawn as, where neither a shape nor a colour says it.</summary>
    public string? Letters { get; init; }
}
