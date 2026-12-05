using Avalonia.Controls;

namespace Nexaflow.Shell.Controls;

/// <summary>A <see cref="ViewModels.SplitPaneNode"/>: its two panes side by side, the splitter between them keeping each at least 30%
/// of the width.</summary>
public partial class SplitPaneView : UserControl
{
    public SplitPaneView() => InitializeComponent();

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var least = e.NewSize.Width * 0.3;
        SplitGrid.ColumnDefinitions[0].MinWidth = least;
        SplitGrid.ColumnDefinitions[2].MinWidth = least;
    }
}
