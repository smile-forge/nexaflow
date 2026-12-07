using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Images.Views;

/// <summary>Draws the New picker's layered-picture options: the canvas setup they make the picture with, in the feature's own look —
/// the picker is the shell's, so the look comes with the options.</summary>
[ViewFor(typeof(NewLayeredPictureOptions))]
public sealed class NewLayeredPictureOptionsView : ContentControl
{
    public NewLayeredPictureOptionsView(NewLayeredPictureOptions options)
    {
        Styles.Add(new StyleInclude(new Uri("avares://Nexaflow.Features.Images/Views/")) { Source = new Uri("ImagesStyles.axaml", UriKind.Relative) });
        Content = new CanvasSetupView { DataContext = options.Setup };
    }
}
