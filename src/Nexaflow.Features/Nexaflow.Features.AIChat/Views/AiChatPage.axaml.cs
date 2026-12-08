using Avalonia.Controls;
using Nexaflow.Features.AIChat.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.AIChat.Views;

/// <summary>
/// Draws an <see cref="AiChatViewModel"/>: the saved conversations, the date range they are listed for and the analysis of one. Everything
/// it shows is bound; opening a conversation from the keyboard or by a double-click is the shared list activation's.
/// </summary>
[ViewFor(typeof(AiChatViewModel))]
internal partial class AiChatPage : UserControl
{
    public AiChatPage() => InitializeComponent();

    public AiChatPage(AiChatViewModel model) : this() => DataContext = model;
}
