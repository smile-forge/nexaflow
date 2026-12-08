using Nexaflow.Features.Common;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Interaction;

namespace Nexaflow.Features.Console.ChatHandlers;

/// <summary>Routes AI-bar keys — Up and Down through the history — to the active Console (<see cref="ConsoleViewModel.HandleChatKey"/>).</summary>
public sealed class ConsoleKeyHandler : IChatKeyHandler
{
    public bool CanHandle(IPageViewModel? pageVm) => pageVm is ConsoleViewModel;

    public ChatKeyResult HandleKey(ConsoleKey key, KeyModifiers modifiers, string currentText, int caretIndex, IPageViewModel? pageVm)
        => pageVm is ConsoleViewModel console ? console.HandleChatKey(key, modifiers, currentText, caretIndex) : ChatKeyResult.NotHandled;
}
