using Avalonia.Controls;
using Avalonia.Input;

using Nexaflow.Shell.Services;

namespace Nexaflow.Shell.Controls;

/// <summary>The reply card above the AI bar: it stays while the pointer is over it, as it does over the reply.</summary>
public partial class AiReplyCard : UserControl
{
    public AiReplyCard()
    {
        InitializeComponent();
        TextClipboarding.Offer(this);
    }

    private void OnCardPointerEntered(object? sender, PointerEventArgs e) => (DataContext as ShellAIResponseHandler)?.Card.PointerOver(true);

    private void OnCardPointerExited(object? sender, PointerEventArgs e) => (DataContext as ShellAIResponseHandler)?.Card.PointerOver(false);
}
