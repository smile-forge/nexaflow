using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>A swatch as a picker offers it: the bank entry, and the id a journey clicks it by. It names the brush rather than
/// holding one, so what a chip shows follows the theme without the list being built again.</summary>
public sealed record SwatchChip(string Key, string Name, string AutomationId);

/// <summary>
/// Picks a <see cref="ColorSpec"/>: the theme default, a token from the <c>Swatch.*</c> bank (which follows the
/// theme), or any colour at all — dragged on a saturation/value square with hue and alpha strips, typed as hex or
/// R/G/B/A, or sampled off the screen with <see cref="ScreenEyedropper"/>.
/// <para>
/// <see cref="Value"/> binds two-way. Set <see cref="AutomationPrefix"/> to the owner's prefix; the parts are
/// <c>{prefix}_Default</c>, <c>_Eyedropper</c>, <c>_Hex</c>, <c>_Red</c>/<c>_Green</c>/<c>_Blue</c>/<c>_Alpha</c> and
/// <c>_Swatch{Name}</c>.
/// </para>
/// </summary>
public partial class ColorPicker : UserControl
{
    private HsvColor _hsv = HsvColor.FromHsv(0, 0, 0.5);
    private byte _alpha = 255;
    private bool _pushing;
    private ColorSpec _original;
    private bool _hasOriginal;

    public ColorPicker()
    {
        InitializeComponent();
        Loaded      += (_, _) => Refresh();
        SizeChanged += (_, _) => PlaceThumbs();

        foreach (var area in new Control[] { SvArea, HueStrip, AlphaStrip })
        {
            area.PointerPressed  += Drag_Start;
            area.PointerMoved    += Drag_Move;
            area.PointerReleased += Drag_End;
        }

        foreach (var box in new[] { HexBox, RedBox, GreenBox, BlueBox, AlphaBox })
        {
            // Ahead of the box's own keys, so Enter commits what was typed whatever the box makes of it.
            box.AddHandler(KeyDownEvent, Value_KeyDown, RoutingStrategies.Tunnel);
            box.LostFocus += Value_LostFocus;
        }
    }

    // ── Value ────────────────────────────────────────────────────────────────

    public static readonly StyledProperty<ColorSpec> ValueProperty =
        AvaloniaProperty.Register<ColorPicker, ColorSpec>(nameof(Value), ColorSpec.Default, defaultBindingMode: BindingMode.TwoWay);

    public ColorSpec Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Whether "Theme default" is offered. Off for a slot that must always hold a colour.</summary>
    public static readonly StyledProperty<bool> AllowDefaultProperty =
        AvaloniaProperty.Register<ColorPicker, bool>(nameof(AllowDefault), true);

    public bool AllowDefault
    {
        get => GetValue(AllowDefaultProperty);
        set => SetValue(AllowDefaultProperty, value);
    }

    /// <summary>Whether a colour may be sampled from anywhere on screen. Off where the place it is used has an eyedropper of its own.</summary>
    public static readonly StyledProperty<bool> AllowScreenSampleProperty =
        AvaloniaProperty.Register<ColorPicker, bool>(nameof(AllowScreenSample), true);

    public bool AllowScreenSample
    {
        get => GetValue(AllowScreenSampleProperty);
        set => SetValue(AllowScreenSampleProperty, value);
    }

    /// <summary>Whether the eyedropper is shown: asked for here, and offered by this system (<see cref="ScreenEyedropper.IsAvailable"/>).</summary>
    public static readonly DirectProperty<ColorPicker, bool> ShowsScreenSampleProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, bool>(nameof(ShowsScreenSample), picker => picker.ShowsScreenSample);

    private bool _showsScreenSample = ScreenEyedropper.IsAvailable;

    public bool ShowsScreenSample { get => _showsScreenSample; private set => SetAndRaise(ShowsScreenSampleProperty, ref _showsScreenSample, value); }

    /// <summary>What "Theme default" looks like where this colour is used, so the square can start from it.</summary>
    public static readonly StyledProperty<Color> DefaultColorProperty =
        AvaloniaProperty.Register<ColorPicker, Color>(nameof(DefaultColor), Colors.Gray);

    public Color DefaultColor
    {
        get => GetValue(DefaultColorProperty);
        set => SetValue(DefaultColorProperty, value);
    }

    /// <summary>Anything that changes when the picker starts on a different colour (another selection, another slot),
    /// so the before/after preview restarts from the value it now holds.</summary>
    public static readonly StyledProperty<object?> BaselineKeyProperty =
        AvaloniaProperty.Register<ColorPicker, object?>(nameof(BaselineKey));

    public object? BaselineKey
    {
        get => GetValue(BaselineKeyProperty);
        set => SetValue(BaselineKeyProperty, value);
    }

    /// <summary>Raised whenever <see cref="Value"/> changes, whether the user picked it or a binding set it.</summary>
    public event EventHandler? ValueChanged;

    /// <summary>Forgets the colour the before/after preview compares against; the next value becomes "before".</summary>
    public void ResetOriginal() => _hasOriginal = false;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ValueProperty)
        {
            ValueChanged?.Invoke(this, EventArgs.Empty);
            if (!_pushing) LoadFrom(change.GetNewValue<ColorSpec>());
        }
        else if (change.Property == DefaultColorProperty)
        {
            if (Value.IsDefault) LoadFrom(Value);
        }
        else if (change.Property == BaselineKeyProperty)
        {
            _hasOriginal = false;
            LoadFrom(Value);
        }
        else if (change.Property == AllowScreenSampleProperty)
        {
            ShowsScreenSample = change.GetNewValue<bool>() && ScreenEyedropper.IsAvailable;
        }
        else if (change.Property == AutomationPrefixProperty)
        {
            ComposeIds(change.GetNewValue<string?>() ?? string.Empty);
        }
    }

    private void LoadFrom(ColorSpec spec)
    {
        if (!_hasOriginal)
        {
            _original    = spec;
            _hasOriginal = true;
        }

        var color = spec.Resolve() ?? DefaultColor;
        _hsv   = KeepingHue(color.ToHsv());
        _alpha = color.A;
        Refresh();
    }

    /// <summary>A grey has no hue of its own; it keeps the one the strip is on rather than jumping it to red.</summary>
    private HsvColor KeepingHue(HsvColor hsv) => hsv.S == 0 || hsv.V == 0 ? HsvColor.FromHsv(_hsv.H, hsv.S, hsv.V) : hsv;

    private Color Current() => HsvColor.FromAhsv(_alpha / 255.0, _hsv.H, _hsv.S, _hsv.V).ToRgb();

    // ── Automation ids ───────────────────────────────────────────────────────

    public static readonly StyledProperty<string> AutomationPrefixProperty =
        AvaloniaProperty.Register<ColorPicker, string>(nameof(AutomationPrefix), string.Empty);

    public string AutomationPrefix
    {
        get => GetValue(AutomationPrefixProperty);
        set => SetValue(AutomationPrefixProperty, value);
    }

    public static readonly DirectProperty<ColorPicker, string> DefaultAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(DefaultAutomationId), picker => picker.DefaultAutomationId);
    public static readonly DirectProperty<ColorPicker, string> EyedropperAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(EyedropperAutomationId), picker => picker.EyedropperAutomationId);
    public static readonly DirectProperty<ColorPicker, string> HexAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(HexAutomationId), picker => picker.HexAutomationId);
    public static readonly DirectProperty<ColorPicker, string> RedAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(RedAutomationId), picker => picker.RedAutomationId);
    public static readonly DirectProperty<ColorPicker, string> GreenAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(GreenAutomationId), picker => picker.GreenAutomationId);
    public static readonly DirectProperty<ColorPicker, string> BlueAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(BlueAutomationId), picker => picker.BlueAutomationId);
    public static readonly DirectProperty<ColorPicker, string> AlphaAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, string>(nameof(AlphaAutomationId), picker => picker.AlphaAutomationId);

    private string _defaultAutomationId = string.Empty, _eyedropperAutomationId = string.Empty, _hexAutomationId = string.Empty,
                   _redAutomationId = string.Empty, _greenAutomationId = string.Empty, _blueAutomationId = string.Empty,
                   _alphaAutomationId = string.Empty;

    public string DefaultAutomationId    { get => _defaultAutomationId;    private set => SetAndRaise(DefaultAutomationIdProperty, ref _defaultAutomationId, value); }
    public string EyedropperAutomationId { get => _eyedropperAutomationId; private set => SetAndRaise(EyedropperAutomationIdProperty, ref _eyedropperAutomationId, value); }
    public string HexAutomationId        { get => _hexAutomationId;        private set => SetAndRaise(HexAutomationIdProperty, ref _hexAutomationId, value); }
    public string RedAutomationId        { get => _redAutomationId;        private set => SetAndRaise(RedAutomationIdProperty, ref _redAutomationId, value); }
    public string GreenAutomationId      { get => _greenAutomationId;      private set => SetAndRaise(GreenAutomationIdProperty, ref _greenAutomationId, value); }
    public string BlueAutomationId       { get => _blueAutomationId;       private set => SetAndRaise(BlueAutomationIdProperty, ref _blueAutomationId, value); }
    public string AlphaAutomationId      { get => _alphaAutomationId;      private set => SetAndRaise(AlphaAutomationIdProperty, ref _alphaAutomationId, value); }

    private void ComposeIds(string prefix)
    {
        DefaultAutomationId    = $"{prefix}_Default";
        EyedropperAutomationId = $"{prefix}_Eyedropper";
        HexAutomationId        = $"{prefix}_Hex";
        RedAutomationId        = $"{prefix}_Red";
        GreenAutomationId      = $"{prefix}_Green";
        BlueAutomationId       = $"{prefix}_Blue";
        AlphaAutomationId      = $"{prefix}_Alpha";
        BuildSwatches();
    }

    // ── Swatches ─────────────────────────────────────────────────────────────

    public static readonly DirectProperty<ColorPicker, IReadOnlyList<SwatchChip>> SwatchesProperty =
        AvaloniaProperty.RegisterDirect<ColorPicker, IReadOnlyList<SwatchChip>>(nameof(Swatches), picker => picker.Swatches);

    private IReadOnlyList<SwatchChip> _swatches = [];

    public IReadOnlyList<SwatchChip> Swatches
    {
        get => _swatches;
        private set => SetAndRaise(SwatchesProperty, ref _swatches, value);
    }

    /// <summary>The resource a chip's background is looked up by, so the chip follows the theme's bank as it is retuned.</summary>
    public static readonly AttachedProperty<string?> BackgroundKeyProperty =
        AvaloniaProperty.RegisterAttached<ColorPicker, TemplatedControl, string?>("BackgroundKey");

    public static string? GetBackgroundKey(TemplatedControl element) => element.GetValue(BackgroundKeyProperty);

    public static void SetBackgroundKey(TemplatedControl element, string? value) => element.SetValue(BackgroundKeyProperty, value);

    static ColorPicker() => BackgroundKeyProperty.Changed.AddClassHandler<TemplatedControl>((chip, e) =>
    {
        if (e.GetNewValue<string?>() is { } key) chip.SetResourceReference(TemplatedControl.BackgroundProperty, key);
        else chip.ClearValue(TemplatedControl.BackgroundProperty);
    });

    /// <summary>
    /// Offers the bank under the current prefix. A list equal to the one on offer is left in place: replacing it would leave a
    /// UI Automation client holding the peers of buttons that are gone.
    /// </summary>
    private void BuildSwatches()
    {
        var chips = SwatchPalette.Keys
            .Select(key => new SwatchChip(key, SwatchPalette.HueName(key), $"{AutomationPrefix}_Swatch{key["Swatch.".Length..]}"))
            .ToList();
        if (!chips.SequenceEqual(Swatches)) Swatches = chips;
    }

    private void Swatch_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: SwatchChip chip }) Value = ColorSpec.FromSwatch(chip.Key);
    }

    private void Default_Click(object? sender, RoutedEventArgs e) => Value = ColorSpec.Default;

    private async void Eyedropper_Click(object? sender, RoutedEventArgs e)
    {
        if (await ScreenEyedropper.PickAsync() is { } color) Push(color);
    }

    // ── Dragging ─────────────────────────────────────────────────────────────

    private void Drag_Start(object? sender, PointerPressedEventArgs e)
    {
        var area = (Control)sender!;
        if (!e.GetCurrentPoint(area).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(area);
        DragTo(area, e.GetPosition(area));
        e.Handled = true;
    }

    private void Drag_Move(object? sender, PointerEventArgs e)
    {
        var area = (Control)sender!;
        if (ReferenceEquals(e.Pointer.Captured, area)) DragTo(area, e.GetPosition(area));
    }

    private void Drag_End(object? sender, PointerReleasedEventArgs e)
    {
        if (ReferenceEquals(e.Pointer.Captured, sender)) e.Pointer.Capture(null);
    }

    private void DragTo(Control area, Point p)
    {
        var size = area.Bounds.Size;
        var x = size.Width  > 0 ? Math.Clamp(p.X / size.Width,  0, 1) : 0;
        var y = size.Height > 0 ? Math.Clamp(p.Y / size.Height, 0, 1) : 0;

        if (area == SvArea)          _hsv   = HsvColor.FromHsv(_hsv.H, x, 1 - y);
        else if (area == HueStrip)   _hsv   = HsvColor.FromHsv(y * 360, _hsv.S, _hsv.V);
        else if (area == AlphaStrip) _alpha = (byte)Math.Round((1 - y) * 255);

        Push(Current(), keepHsv: true);
    }

    // ── Typed values ─────────────────────────────────────────────────────────

    private void Value_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Commit((TextBox)sender!);
        e.Handled = true;
    }

    private void Value_LostFocus(object? sender, RoutedEventArgs e) => Commit((TextBox)sender!);

    private void Commit(TextBox box)
    {
        var current = Current();
        if (box == HexBox)
        {
            if (TryParseHex(box.Text, out var parsed)) Push(parsed);
            else Refresh();
            return;
        }

        if (!byte.TryParse((box.Text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var channel))
        {
            Refresh();
            return;
        }

        if (box == RedBox)        current = Color.FromArgb(current.A, channel, current.G, current.B);
        else if (box == GreenBox) current = Color.FromArgb(current.A, current.R, channel, current.B);
        else if (box == BlueBox)  current = Color.FromArgb(current.A, current.R, current.G, channel);
        else if (box == AlphaBox) current = Color.FromArgb(channel, current.R, current.G, current.B);
        Push(current);
    }

    /// <summary>Hex with or without its <c>#</c>, in any of the lengths the colour syntax has (<c>RGB</c>, <c>ARGB</c>,
    /// <c>RRGGBB</c>, <c>AARRGGBB</c>).</summary>
    public static bool TryParseHex(string? text, out Color color)
    {
        color = default;
        text  = text?.Trim();
        if (string.IsNullOrEmpty(text)) return false;
        if (!text.StartsWith('#')) text = "#" + text;
        return text.Length is 4 or 5 or 7 or 9 && Color.TryParse(text, out color);
    }

    // ── Pushing out, painting in ─────────────────────────────────────────────

    private void Push(Color color, bool keepHsv = false)
    {
        if (!keepHsv)
        {
            _hsv   = KeepingHue(color.ToHsv());
            _alpha = color.A;
        }

        _pushing = true;
        try { Value = ColorSpec.Custom(color); }
        finally { _pushing = false; }
        Refresh();
    }

    private void Refresh()
    {
        var color  = Current();
        var opaque = Color.FromRgb(color.R, color.G, color.B);

        SvHue.Fill     = new SolidColorBrush(HsvColor.FromHsv(_hsv.H, 1, 1).ToRgb());
        SvThumb.Fill   = new SolidColorBrush(opaque);
        AlphaFill.Fill = new LinearGradientBrush
        {
            StartPoint    = RelativePoint.TopLeft,
            EndPoint      = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(opaque, 0), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1) },
        };

        PreviewNew.Background = new SolidColorBrush(Value.IsDefault ? DefaultColor : color);
        PreviewOld.Background = new SolidColorBrush(_original.Resolve() ?? DefaultColor);

        SelectionLabel.Text = Value.Kind switch
        {
            ColorSpecKind.Default => Str.Get("Common.ColorPicker.IsThemeDefault"),
            ColorSpecKind.Swatch  => Str.Format("Common.ColorPicker.IsSwatch", SwatchPalette.HueName(Value.SwatchKey!)),
            _                     => Str.Get("Common.ColorPicker.IsCustom"),
        };

        SetUnlessEditing(HexBox,   color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}");
        SetUnlessEditing(RedBox,   color.R.ToString(CultureInfo.InvariantCulture));
        SetUnlessEditing(GreenBox, color.G.ToString(CultureInfo.InvariantCulture));
        SetUnlessEditing(BlueBox,  color.B.ToString(CultureInfo.InvariantCulture));
        SetUnlessEditing(AlphaBox, color.A.ToString(CultureInfo.InvariantCulture));

        PlaceThumbs();
    }

    private static void SetUnlessEditing(TextBox box, string text)
    {
        if (!box.IsFocused) box.Text = text;
    }

    private void PlaceThumbs()
    {
        Canvas.SetLeft(SvThumb, _hsv.S * SvArea.Bounds.Width - SvThumb.Width / 2);
        Canvas.SetTop(SvThumb, (1 - _hsv.V) * SvArea.Bounds.Height - SvThumb.Height / 2);

        HueThumb.Width = HueStrip.Bounds.Width;
        Canvas.SetTop(HueThumb, _hsv.H / 360 * HueStrip.Bounds.Height - HueThumb.Height / 2);

        AlphaThumb.Width = AlphaStrip.Bounds.Width;
        Canvas.SetTop(AlphaThumb, (1 - _alpha / 255.0) * AlphaStrip.Bounds.Height - AlphaThumb.Height / 2);
    }
}
