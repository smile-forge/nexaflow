using Avalonia.Controls;
using Nexaflow.Features.Video.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Video.Views;

/// <summary>Gen Video's options in the New picker: bound to a <see cref="GenerateVideoOptions"/>.</summary>
[ViewFor(typeof(GenerateVideoOptions))]
public partial class GenerateVideoOptionsView : UserControl
{
    public GenerateVideoOptionsView() => InitializeComponent();

    public GenerateVideoOptionsView(GenerateVideoOptions options) : this() => DataContext = options;
}
