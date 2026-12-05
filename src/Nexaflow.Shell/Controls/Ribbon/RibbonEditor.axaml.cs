using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Shell.Controls.Ribbon;

/// <summary>The ribbon editor's view. Everything it does is <see cref="ViewModels.RibbonEditorViewModel"/>'s; the window builds it only
/// while the editor is open.</summary>
public partial class RibbonEditor : UserControl
{
    public static readonly StyledProperty<double> RibbonWidthProperty =
        AvaloniaProperty.Register<RibbonEditor, double>(nameof(RibbonWidth), double.NaN);

    public RibbonEditor() => InitializeComponent();

    /// <summary>The live ribbon's width, which the editing card matches.</summary>
    public double RibbonWidth
    {
        get => GetValue(RibbonWidthProperty);
        set => SetValue(RibbonWidthProperty, value);
    }
}
