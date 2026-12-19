using Avalonia.Controls;
using Avalonia.Input;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// A web page over the whole display. The tab's view carries its browser onto <c>Stage</c> when the page asks for full screen and back
/// when it leaves it; the page's own Escape leaves it, and so does Escape pressed while the window rather than the page has the keys.
/// </summary>
public partial class FullScreenWebWindow : Window
{
    public FullScreenWebWindow() => InitializeComponent();

    /// <summary>Escape, pressed while the window rather than the page has the keys: the page is to leave full screen.</summary>
    public event Action? LeaveRequested;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            LeaveRequested?.Invoke();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}
