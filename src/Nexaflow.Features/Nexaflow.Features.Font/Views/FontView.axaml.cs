using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Font.Views;

/// <summary>
/// Draws a <see cref="FontViewModel"/>: the compare list and the selected font's details. What it holds here is only what a view
/// knows — taking the keyboard when the page is first shown, and Delete on the list removing the selected font. Made once for its
/// page and kept until the page closes, when it lets the page's fonts go, and with them the faces it drew.
/// </summary>
[ViewFor(typeof(FontViewModel))]
public partial class FontView : UserControl, IDisposable
{
    private FontViewModel? _page;

    public FontView() => InitializeComponent();

    public FontView(FontViewModel page) : this()
    {
        _page = page;
        DataContext = page;
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Focus();
    }

    private void FontList_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || e.KeyModifiers != KeyModifiers.None || _page?.SelectedFont is not { } selected) return;
        _page.RemoveFontCommand.Execute(selected);
        e.Handled = true;
    }

    /// <summary>The page closed: its fonts are let go, and the faces drawn from their files leave the font manager.</summary>
    public void Dispose()
    {
        _page?.Dispose();
        _page = null;
    }
}
