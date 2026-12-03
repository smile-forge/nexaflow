using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The zoom control every text surface wears: the current percentage, and a click-through popup of
/// presets. It drives a <see cref="TextZoom"/>; the keyboard and Ctrl+wheel routes belong to the host,
/// because they are gestures over the <em>content</em> rather than over this chip.
/// <para>
/// Set <see cref="PagePrefix"/> to the page's automation prefix ("Text", "Markdown", "Hex") and the
/// chip's ids compose from it — <c>{PagePrefix}_ZoomLabel</c> and <c>{PagePrefix}_Zoom{percent}</c> — so
/// each page keeps ids of its own without a per-page copy of the markup. The presets are built here
/// rather than declared in the markup for exactly that reason: an id per row has to be composed, and a
/// bound one is invisible to a journey.
/// </para>
/// </summary>
public partial class ZoomChip : UserControl
{
    /// <summary>The page's zoom state. Required — with none the chip renders nothing to click.</summary>
    public static readonly StyledProperty<TextZoom?> ZoomProperty =
        AvaloniaProperty.Register<ZoomChip, TextZoom?>(nameof(Zoom));

    /// <summary>Automation prefix for the host page — "Text", "Markdown", "Hex".</summary>
    public static readonly StyledProperty<string> PagePrefixProperty =
        AvaloniaProperty.Register<ZoomChip, string>(nameof(PagePrefix), string.Empty);

    // Exposed as a read-only property so the markup can bind it, matching SearchStatusChip.
    public static readonly DirectProperty<ZoomChip, string> AutomationIdLabelProperty =
        AvaloniaProperty.RegisterDirect<ZoomChip, string>(nameof(AutomationIdLabel), chip => chip.AutomationIdLabel);

    private string _automationIdLabel = string.Empty;

    public ZoomChip() => InitializeComponent();

    public TextZoom? Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public string PagePrefix
    {
        get => GetValue(PagePrefixProperty);
        set => SetValue(PagePrefixProperty, value);
    }

    public string AutomationIdLabel
    {
        get => _automationIdLabel;
        private set => SetAndRaise(AutomationIdLabelProperty, ref _automationIdLabel, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PagePrefixProperty)
        {
            AutomationIdLabel = $"{change.GetNewValue<string?>() ?? string.Empty}_ZoomLabel";
            BuildPresets();
        }
        else if (change.Property == ZoomProperty)
        {
            BuildPresets();
        }
    }

    /// <summary>
    /// Rebuilds the preset rows. Runs on either input changing because an id is composed from the prefix
    /// and the row from the zoom's own preset list — neither is knowable until both are set, and the
    /// order a host sets two properties in is not ours to assume.
    /// </summary>
    private void BuildPresets()
    {
        PresetPanel.Children.Clear();
        if (Zoom is not { } zoom) return;

        var theme = (ControlTheme)Resources["ZoomPresetButton"]!;
        foreach (var percent in zoom.Presets)
        {
            var button = new Button
            {
                Content = $"{percent}%",
                Theme   = theme,
                Tag     = percent,
            };
            AutomationProperties.SetAutomationId(button, $"{PagePrefix}_Zoom{percent}");
            button.Click += OnPresetClick;
            PresetPanel.Children.Add(button);
        }
    }

    private void OnPresetClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int percent } && Zoom is { } zoom)
            zoom.Percent = percent;
        ZoomPopup.IsOpen = false;
    }

    private void ZoomLabel_Tapped(object? sender, TappedEventArgs e)
    {
        if (Zoom is null) return;
        ZoomPopup.IsOpen = true;
        e.Handled = true;
    }
}
