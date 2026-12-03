using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>How a <see cref="ModalCard"/>'s border reads.</summary>
public enum ModalTone
{
    /// <summary>An ordinary form.</summary>
    Neutral,

    /// <summary>A form that should draw the eye.</summary>
    Accent,

    /// <summary>A form whose confirm destroys something.</summary>
    Danger,
}

/// <summary>
/// The shared chrome of a tab-modal form: a scrim over the area it covers (it swallows clicks, so nothing
/// behind it can be reached) and a centred, themed card holding the <see cref="HeaderedContentControl.Header"/>
/// and the form. A <i>question</i> — yes/no, one line of text — is not a form: ask it through
/// <c>IShellServices.ConfirmAsync</c> / <c>ShowPrompt</c>, which are window-modal.
/// <para>
/// Only the chrome is shared — <see cref="TemplatedControl.Background"/> is the card's (the theme's surface unless a form was
/// designed on another); the scrim is always the theme's <c>ScrimBrush</c>. The form's content, bindings and AutomationIds
/// stay the feature's own, so a journey clicks exactly what it clicked before. Put one in the view's root grid spanning the
/// area it blocks, bind <see cref="IsOpen"/>, and hand it the form's cancel command so Escape backs out:
/// <code>&lt;ctrl:ModalCard Grid.RowSpan="2" Header="Take snapshot" CardWidth="360"
///     IsOpen="{Binding TakeSnapshotVisible}" CancelCommand="{Binding CancelTakeSnapshotCommand}"&gt;
///     …the form…
/// &lt;/ctrl:ModalCard&gt;</code>
/// Its template is <c>Themes/Generic.axaml</c>'s; <c>:open</c>, <c>:accent</c> and <c>:danger</c> are what it styles by.
/// </para>
/// </summary>
[PseudoClasses(":open", ":accent", ":danger")]
public class ModalCard : HeaderedContentControl
{
    private readonly KeyBinding _escape = new() { Gesture = new KeyGesture(Key.Escape) };

    public ModalCard() => KeyBindings.Add(_escape);

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<ModalCard, bool>(nameof(IsOpen));

    public static readonly StyledProperty<ModalTone> ToneProperty =
        AvaloniaProperty.Register<ModalCard, ModalTone>(nameof(Tone), ModalTone.Neutral);

    public static readonly StyledProperty<ICommand?> CancelCommandProperty =
        AvaloniaProperty.Register<ModalCard, ICommand?>(nameof(CancelCommand));

    public static readonly StyledProperty<double> CardWidthProperty =
        AvaloniaProperty.Register<ModalCard, double>(nameof(CardWidth), double.NaN);

    public static readonly StyledProperty<double> CardMinWidthProperty =
        AvaloniaProperty.Register<ModalCard, double>(nameof(CardMinWidth), 0.0);

    public static readonly StyledProperty<double> CardMaxWidthProperty =
        AvaloniaProperty.Register<ModalCard, double>(nameof(CardMaxWidth), double.PositiveInfinity);

    public static readonly StyledProperty<double> CardMaxHeightProperty =
        AvaloniaProperty.Register<ModalCard, double>(nameof(CardMaxHeight), double.PositiveInfinity);

    /// <summary>Shown while true; not visible otherwise, so a closed card takes no layout and blocks nothing.</summary>
    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>The card's border — <see cref="ModalTone.Danger"/> for a form whose confirm destroys something.</summary>
    public ModalTone Tone
    {
        get => GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <summary>What Escape runs — normally the command the form's own Cancel button runs.</summary>
    public ICommand? CancelCommand
    {
        get => GetValue(CancelCommandProperty);
        set => SetValue(CancelCommandProperty, value);
    }

    /// <summary>The card's width; unset sizes it to its content.</summary>
    public double CardWidth
    {
        get => GetValue(CardWidthProperty);
        set => SetValue(CardWidthProperty, value);
    }

    public double CardMinWidth
    {
        get => GetValue(CardMinWidthProperty);
        set => SetValue(CardMinWidthProperty, value);
    }

    public double CardMaxWidth
    {
        get => GetValue(CardMaxWidthProperty);
        set => SetValue(CardMaxWidthProperty, value);
    }

    /// <summary>Caps the card's height; a form that can grow (a list, a tree) scrolls inside it.</summary>
    public double CardMaxHeight
    {
        get => GetValue(CardMaxHeightProperty);
        set => SetValue(CardMaxHeightProperty, value);
    }

    /// <summary>What Escape is bound to, for a test to see it follow <see cref="CancelCommand"/>.</summary>
    internal KeyBinding Escape => _escape;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsOpenProperty)
        {
            var open = change.GetNewValue<bool>();
            PseudoClasses.Set(":open", open);
            if (open) FocusInside();
        }
        else if (change.Property == ToneProperty)
        {
            var tone = change.GetNewValue<ModalTone>();
            PseudoClasses.Set(":accent", tone == ModalTone.Accent);
            PseudoClasses.Set(":danger", tone == ModalTone.Danger);
        }
        else if (change.Property == CancelCommandProperty)
        {
            // A key binding with no command does nothing, which is what Escape should do with no cancel to run.
            _escape.Command = change.GetNewValue<ICommand?>()!;
        }
    }

    // Focus moves into the card as it opens: Escape reaches the card only from inside it, and a keyboard user should not have
    // to tab through the page it now covers. A card that was not visible has not been templated, so its form has nothing to
    // focus until the layout pass that shows it — that pass is what this waits for. Skipped when focus is already inside, so
    // a form that focuses its own first box keeps it.
    private void FocusInside()
    {
        LayoutUpdated -= FocusOnceLaidOut;
        LayoutUpdated += FocusOnceLaidOut;
    }

    private void FocusOnceLaidOut(object? sender, EventArgs e)
    {
        LayoutUpdated -= FocusOnceLaidOut;
        if (!IsOpen || IsKeyboardFocusWithin) return;
        this.GetVisualDescendants()
            .OfType<InputElement>()
            .FirstOrDefault(element => element.Focusable && element.IsEffectivelyEnabled && element.IsEffectivelyVisible
                                       && KeyboardNavigation.GetIsTabStop(element))
            ?.Focus(NavigationMethod.Tab);
    }
}
