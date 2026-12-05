using System.Globalization;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

using Nexaflow.Features.Common;
using Nexaflow.Localization;
using Nexaflow.Shell.Platform;
using Nexaflow.Shell.Services;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The AI bar's text box: Enter sends (<see cref="SendCommand"/>) and Shift+Enter starts a new line; <see cref="CompletionText"/> is
/// drawn as faint text after what is typed, and Tab takes it. The active page may claim a key first (<see cref="KeyInterceptor"/>).
/// The hint while empty is Avalonia's own <see cref="TextBox.PlaceholderText"/>. While the user is away from the machine the caret
/// stops blinking, so an idle window draws nothing.
/// </summary>
public class PlaceholderTextBox : TextBox
{
    public static readonly StyledProperty<ICommand?> SendCommandProperty =
        AvaloniaProperty.Register<PlaceholderTextBox, ICommand?>(nameof(SendCommand));

    public static readonly StyledProperty<string?> CompletionTextProperty =
        AvaloniaProperty.Register<PlaceholderTextBox, string?>(nameof(CompletionText));

    /// <summary>How often the box looks at whether the user is away.</summary>
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromSeconds(30);

    /// <summary>How long the user is away before the caret stops blinking.</summary>
    private static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(2);

    private readonly CompletionGhost _ghost;
    private TextPresenter? _presenter;
    private DispatcherTimer? _idlePoll;
    private TimeSpan _blink;
    private bool _still;

    public PlaceholderTextBox()
    {
        AcceptsReturn = true;   // Shift+Enter and a paste insert new lines; a bare Enter sends
        TextWrapping  = TextWrapping.Wrap;
        _ghost        = new CompletionGhost(this);
        ContextFlyout = EditingMenu();

        AddHandler(KeyDownEvent, OnKeyTunnel, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, _) => Wake(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    public ICommand? SendCommand
    {
        get => GetValue(SendCommandProperty);
        set => SetValue(SendCommandProperty, value);
    }

    /// <summary>The rest of what is typed, as the inline completion offers it; drawn after the text, and taken by Tab.</summary>
    public string? CompletionText
    {
        get => GetValue(CompletionTextProperty);
        set => SetValue(CompletionTextProperty, value);
    }

    /// <summary>
    /// Offered each key before the box's own handling, so the active page's feature can claim one — the terminal's Up/Down history,
    /// Tab path completion. Given the key, the modifiers held, the text and the caret; says whether it took the key and any text that
    /// replaces the box's. A completion on show still takes Tab first.
    /// </summary>
    public Func<ConsoleKey, Interaction.KeyModifiers, string, int, ChatKeyResult>? KeyInterceptor { get; set; }

    /// <summary>Where the box learns the user is away from the machine; unset, the caret always blinks.</summary>
    public IUserIdleClock? IdleClock { get; set; }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_presenter is not null) AdornerLayer.SetAdorner(_presenter, null);
        _presenter = e.NameScope.Find<TextPresenter>("PART_TextPresenter");
        if (_presenter is not null) AdornerLayer.SetAdorner(_presenter, _ghost);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CompletionTextProperty || change.Property == TextProperty || change.Property == IsFocusedProperty)
            _ghost.InvalidateVisual();
    }

    // ── Keys: a completion, the page's claim, then Enter ──────────────────

    private void OnKeyTunnel(object? sender, KeyEventArgs e)
    {
        Wake();

        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.None && CompletionText is { Length: > 0 } suggestion)
        {
            CompletionText = null;
            Text           = (Text ?? string.Empty) + suggestion;
            CaretIndex     = Text.Length;
            e.Handled      = true;
            return;
        }

        if (KeyInterceptor is not null)
        {
            var result = KeyInterceptor(e.Key.ToConsoleKey(), e.KeyModifiers.ToKeyModifiers(), Text ?? string.Empty, CaretIndex);
            if (result.Handled)
            {
                if (result.NewText is not null)
                {
                    Text       = result.NewText;
                    CaretIndex = result.NewCaretIndex < 0 ? Text.Length : Math.Min(result.NewCaretIndex, Text.Length);
                }
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            if (SendCommand?.CanExecute(null) == true) SendCommand.Execute(null);
        }
    }

    // ── The editing menu, in the user's language ──────────────────────────

    private MenuFlyout EditingMenu()
    {
        MenuItem Item(string key, Action run, Func<bool> can)
        {
            var item = new MenuItem { Header = Str.Get(key) };
            item.Click += (_, _) => run();
            item.AttachedToVisualTree += (_, _) => item.IsEnabled = can();
            return item;
        }

        var menu = new MenuFlyout();
        menu.Items.Add(Item("Shell.Text.Cut", Cut, () => CanCut));
        menu.Items.Add(Item("Shell.Text.Copy", Copy, () => CanCopy));
        menu.Items.Add(Item("Shell.Text.Paste", Paste, () => CanPaste));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Shell.Text.SelectAll", SelectAll, () => !string.IsNullOrEmpty(Text)));
        return menu;
    }

    // ── A still caret while the user is away ──────────────────────────────
    // A blinking caret redraws the window twice a second for as long as the box has focus, so an idle shell is never quite idle.
    // Once the user has been away from the machine for IdleThreshold the caret is held still; the first sign of them — a key, a
    // press, the window coming forward, or the poll seeing fresh input — sets it blinking again.

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _blink = CaretBlinkInterval;
        if (TopLevel.GetTopLevel(this) is WindowBase window) window.Activated += OnWindowActivated;
        if (IdleClock is null) return;

        _idlePoll = new DispatcherTimer(IdlePollInterval, DispatcherPriority.Background, OnIdlePoll);
        _idlePoll.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (e.RootVisual is WindowBase window) window.Activated -= OnWindowActivated;
        _idlePoll?.Stop();
        _idlePoll = null;
        Wake();
    }

    private void OnWindowActivated(object? sender, EventArgs e) => Wake();

    private void OnIdlePoll(object? sender, EventArgs e)
    {
        if (IdleClock!.SinceLastInput >= IdleThreshold) HoldStill();
        else Wake();
    }

    private void HoldStill()
    {
        if (_still) return;
        _still             = true;
        CaretBlinkInterval = TimeSpan.Zero;
    }

    private void Wake()
    {
        if (!_still) return;
        _still             = false;
        CaretBlinkInterval = _blink;
    }

    /// <summary>
    /// The completion, drawn over the box's text where the typing ends: an adorner on the text presenter, so it lies above the box's
    /// own background and moves with its text.
    /// </summary>
    private sealed class CompletionGhost : Control
    {
        private readonly PlaceholderTextBox _box;

        public CompletionGhost(PlaceholderTextBox box)
        {
            _box             = box;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            var text = _box.Text;
            if (!_box.IsFocused || string.IsNullOrEmpty(text) || _box.CompletionText is not { Length: > 0 } completion) return;
            if (_box._presenter?.TextLayout is not { } layout) return;

            var end   = layout.HitTestTextPosition(text.Length);
            var brush = _box.TryFindResource("TextMutedBrush", _box.ActualThemeVariant, out var found) && found is IBrush muted
                ? muted
                : _box.Foreground;
            var ghost = new FormattedText(completion, CultureInfo.CurrentCulture, _box.FlowDirection,
                new Typeface(_box.FontFamily, _box.FontStyle, _box.FontWeight, _box.FontStretch), _box.FontSize, brush);
            context.DrawText(ghost, new Point(end.Right, end.Top));
        }
    }
}
