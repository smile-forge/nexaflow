using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

using Nexaflow.Icons;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// Search and pick an icon from every set <see cref="IconCatalog"/> holds. <see cref="SelectedIcon"/> binds two-way, and is null while there is nothing to pick for. Set
/// <see cref="AutomationPrefix"/> to the owner's prefix: the search box is <c>{prefix}_Search</c>, the set chips <c>{prefix}_SetAll</c> /
/// <c>_SetEmoji</c> / <c>_SetFluent</c> / <c>_SetFluentFilled</c>, and each icon <c>{prefix}_Icon_{Set}_{Name}</c>.
/// </summary>
public partial class IconPicker : UserControl
{
    private const double CellWidth = 40;

    /// <summary>The width a vertical scroll bar takes, left free so a full row never needs a horizontal one.</summary>
    private const double ScrollBarAllowance = 14;

    public static readonly StyledProperty<IconRef?> SelectedIconProperty =
        AvaloniaProperty.Register<IconPicker, IconRef?>(nameof(SelectedIcon), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> AutomationPrefixProperty =
        AvaloniaProperty.Register<IconPicker, string>(nameof(AutomationPrefix), "IconPicker");

    public IconPicker()
    {
        InitializeComponent();
        Root.DataContext = ViewModel;
        ViewModel.Picked += icon => SelectedIcon = icon;
    }

    public IconPickerViewModel ViewModel { get; } = new();

    public IconRef? SelectedIcon
    {
        get => GetValue(SelectedIconProperty);
        set => SetValue(SelectedIconProperty, value);
    }

    public string AutomationPrefix
    {
        get => GetValue(AutomationPrefixProperty);
        set => SetValue(AutomationPrefixProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIconProperty) ViewModel.Selected = SelectedIcon ?? default;
        else if (change.Property == AutomationPrefixProperty) ViewModel.AutomationPrefix = AutomationPrefix;
    }

    /// <summary>Puts the caret in the search box, for a host that opens straight into searching.</summary>
    public void FocusSearch() => Search.FocusInput();

    private void OnIconGridSizeChanged(object? sender, SizeChangedEventArgs e)
        => ViewModel.Columns = Math.Max(1, (int)((e.NewSize.Width - ScrollBarAllowance - 2) / CellWidth));
}
