using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Localization;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The filter box a list wears: a magnifier, a watermark that shows while it is empty, and a clear button that
/// shows while it is not. Esc clears it too. <see cref="Text"/> binds two-way and updates as the user types.
/// <para>
/// Set <see cref="AutomationPrefix"/> to the owner's prefix; the input is <c>{prefix}_Search</c> and the clear
/// button <c>{prefix}_SearchClear</c>.
/// </para>
/// </summary>
public partial class SearchBox : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<SearchBox, string>(nameof(Text), string.Empty, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> PlaceholderProperty =
        AvaloniaProperty.Register<SearchBox, string>(nameof(Placeholder), string.Empty);

    public static readonly StyledProperty<string> AutomationPrefixProperty =
        AvaloniaProperty.Register<SearchBox, string>(nameof(AutomationPrefix), string.Empty);

    public static readonly DirectProperty<SearchBox, string> InputAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<SearchBox, string>(nameof(InputAutomationId), box => box.InputAutomationId);

    public static readonly DirectProperty<SearchBox, string> ClearAutomationIdProperty =
        AvaloniaProperty.RegisterDirect<SearchBox, string>(nameof(ClearAutomationId), box => box.ClearAutomationId);

    private string _inputAutomationId = string.Empty;
    private string _clearAutomationId = string.Empty;

    public SearchBox()
    {
        InitializeComponent();
        Placeholder = Str.Get("Common.Search.Placeholder");

        // Ahead of the box's own keys, so Esc empties the filter rather than being the box's to ignore.
        Input.AddHandler(KeyDownEvent, Input_KeyDown, RoutingStrategies.Tunnel);
        Input.GotFocus  += (_, _) => Frame.Classes.Set("typing", true);
        Input.LostFocus += (_, _) => Frame.Classes.Set("typing", false);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string AutomationPrefix
    {
        get => GetValue(AutomationPrefixProperty);
        set => SetValue(AutomationPrefixProperty, value);
    }

    public string InputAutomationId
    {
        get => _inputAutomationId;
        private set => SetAndRaise(InputAutomationIdProperty, ref _inputAutomationId, value);
    }

    public string ClearAutomationId
    {
        get => _clearAutomationId;
        private set => SetAndRaise(ClearAutomationIdProperty, ref _clearAutomationId, value);
    }

    /// <summary>Puts the caret in the box, for a host that opens straight into searching.</summary>
    public void FocusInput() => Input.Focus();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != AutomationPrefixProperty) return;

        var prefix = change.GetNewValue<string?>() ?? string.Empty;
        InputAutomationId = $"{prefix}_Search";
        ClearAutomationId = $"{prefix}_SearchClear";
    }

    private void Clear_Click(object? sender, RoutedEventArgs e)
    {
        Text = string.Empty;
        Input.Focus();
    }

    private void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || string.IsNullOrEmpty(Text)) return;
        Text      = string.Empty;
        e.Handled = true;
    }
}
