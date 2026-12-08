using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Font.Views;

/// <summary>
/// Draws a <see cref="FontPickerViewModel"/> in the shell's overlay host — see <c>FontPickerView.axaml</c>. The search box takes the
/// keyboard as the panel opens, so a family can be typed for at once.
/// </summary>
[ViewFor(typeof(FontPickerViewModel))]
public partial class FontPickerView : UserControl
{
    public FontPickerView() => InitializeComponent();

    public FontPickerView(FontPickerViewModel picker) : this() => DataContext = picker;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Search.Focus();
    }
}
