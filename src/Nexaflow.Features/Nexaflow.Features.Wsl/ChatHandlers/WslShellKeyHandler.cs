using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Wsl.ChatHandlers;

/// <summary>
/// Routes AI-bar keys to the active WSL shell: Up and Down through the history (<see cref="WslShellViewModel.HandleChatKey"/>), and
/// Ctrl+Enter, which runs what is in the bar in the background — the shell stays free, and the person is told when it ends.
/// </summary>
public sealed class WslShellKeyHandler : IChatKeyHandler
{
    public bool CanHandle(IPageViewModel? pageVm) => pageVm is WslShellViewModel;

    public ChatKeyResult HandleKey(ConsoleKey key, KeyModifiers modifiers, string currentText, int caretIndex, IPageViewModel? pageVm)
    {
        if (pageVm is not WslShellViewModel shell) return ChatKeyResult.NotHandled;
        if (key == ConsoleKey.Enter && modifiers == KeyModifiers.Control)
            return shell.RunInBackground(currentText.TrimStart('>')) ? new ChatKeyResult(true, string.Empty, 0) : ChatKeyResult.NotHandled;
        return shell.HandleChatKey(key, modifiers, currentText, caretIndex);
    }
}
