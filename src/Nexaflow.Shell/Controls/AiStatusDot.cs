using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;

using Nexaflow.Localization;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The AI bar's status. One state shows, the first of: busy (<c>:busy</c> — the AI is working, the dot pulses in size); a handler
/// of the page's own takes what is typed (<c>:handler</c> — its symbol in a disc); a warning (<c>:warning</c> — what is typed for the
/// AI will not reach it, a ring around ⚠, the warning its tooltip and its item status); listening (<c>:listening</c> — no single
/// handler, the dot breathes); else ready. How each looks is the control theme's, from the <c>AiStatus.*</c> tokens, so a theme
/// can art-direct the dot.
/// </summary>
[PseudoClasses(Busy, Handler, Warned, Listening)]
public sealed class AiStatusDot : TemplatedControl
{
    private const string Busy      = ":busy";
    private const string Handler   = ":handler";
    private const string Warned    = ":warning";
    private const string Listening = ":listening";

    public static readonly StyledProperty<bool> IsBusyProperty =
        AvaloniaProperty.Register<AiStatusDot, bool>(nameof(IsBusy));

    public static readonly StyledProperty<string?> HandlerSymbolProperty =
        AvaloniaProperty.Register<AiStatusDot, string?>(nameof(HandlerSymbol));

    public static readonly StyledProperty<bool> IsListeningProperty =
        AvaloniaProperty.Register<AiStatusDot, bool>(nameof(IsListening));

    public static readonly StyledProperty<string?> WarningProperty =
        AvaloniaProperty.Register<AiStatusDot, string?>(nameof(Warning));

    public AiStatusDot() => ShowState();

    public bool IsBusy
    {
        get => GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public string? HandlerSymbol
    {
        get => GetValue(HandlerSymbolProperty);
        set => SetValue(HandlerSymbolProperty, value);
    }

    public bool IsListening
    {
        get => GetValue(IsListeningProperty);
        set => SetValue(IsListeningProperty, value);
    }

    /// <summary>Why what is typed for the AI will not reach it — the host Nexaflow's own models run in out of reach — or null.</summary>
    public string? Warning
    {
        get => GetValue(WarningProperty);
        set => SetValue(WarningProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsBusyProperty || change.Property == HandlerSymbolProperty
            || change.Property == IsListeningProperty || change.Property == WarningProperty)
            ShowState();
    }

    private void ShowState()
    {
        var busy     = IsBusy;
        var handler  = !busy && HandlerSymbol is { Length: > 0 };
        var warned   = !busy && !handler && Warning is { Length: > 0 };
        var listened = !busy && !handler && !warned && IsListening;

        PseudoClasses.Set(Busy, busy);
        PseudoClasses.Set(Handler, handler);
        PseudoClasses.Set(Warned, warned);
        PseudoClasses.Set(Listening, listened);

        ToolTip.SetTip(this,
            busy     ? Str.Get("Shell.AiBar.Status.Busy") :
            handler  ? Str.Format("Shell.AiBar.Status.HandlerFormat", HandlerSymbol!) :
            warned   ? Warning :
            listened ? Str.Get("Shell.AiBar.Status.Listening") :
                       Str.Get("Shell.AiBar.Status.Ready"));
        AutomationProperties.SetItemStatus(this, warned ? Warning : "");
    }
}
