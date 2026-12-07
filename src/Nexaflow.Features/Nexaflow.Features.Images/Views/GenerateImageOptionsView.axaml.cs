using Avalonia.Controls;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>Gen Image's options — in the New picker, and wherever a picture is drawn into a canvas: bound to a
/// <see cref="GenerateImageOptions"/>.</summary>
[ViewFor(typeof(GenerateImageOptions))]
public partial class GenerateImageOptionsView : UserControl
{
    public GenerateImageOptionsView() => InitializeComponent();

    public GenerateImageOptionsView(GenerateImageOptions options) : this() => DataContext = options;
}
