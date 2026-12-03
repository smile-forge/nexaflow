using Avalonia;
using Avalonia.Controls;
using Nexaflow.Interaction;

namespace Nexaflow.Visuals.Avalonia.Common.Drafts;

/// <summary>
/// The strip a viewer shows over a draft — a file made for the user and not yet saved — with its Save as. Its DataContext
/// is the page's <see cref="DraftSaving"/>; with none, it is not shown.
/// </summary>
public partial class DraftBanner : UserControl
{
    /// <summary>Whether the strip carries its own Save as: false on a page whose Save already asks where a draft goes.</summary>
    public static readonly StyledProperty<bool> OffersSaveAsProperty =
        AvaloniaProperty.Register<DraftBanner, bool>(nameof(OffersSaveAs), true);

    public DraftBanner() => InitializeComponent();

    public bool OffersSaveAs
    {
        get => GetValue(OffersSaveAsProperty);
        set => SetValue(OffersSaveAsProperty, value);
    }
}
