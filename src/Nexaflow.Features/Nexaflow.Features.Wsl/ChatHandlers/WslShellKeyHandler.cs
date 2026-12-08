using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Wsl.ChatHandlers;

/// <summary>Routes AI-bar keys — Up and Down through the history — to the active WSL shell (<see cref="WslShellViewModel.HandleChatKey"/>).</summary>
public sealed class WslShellKeyHandler : IChatKeyHandler
{
    public bool CanHandle(IPageViewModel? pageVm) => pageVm is WslShellViewModel;

    public ChatKeyResult HandleKey(ConsoleKey key, KeyModifiers modifiers, string currentText, int caretIndex, IPageViewModel? pageVm)
        => pageVm is WslShellViewModel shell ? shell.HandleChatKey(key, modifiers, currentText, caretIndex) : ChatKeyResult.NotHandled;
}
