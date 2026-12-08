using Nexaflow.Features.Common;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Terminal;
using Nexaflow.Visuals.Avalonia.Terminal;

namespace Nexaflow.Features.Console.ChatHandlers;

/// <summary>
/// Turns a file dropped onto the AI bar into its quoted path(s), as cmd names them. Kind-matched, so a path can be dropped in on any
/// tab — except another terminal's (a page the terminal surface types into), whose own feature names the path as its shell does.
/// </summary>
public sealed class ConsoleDropHandler : IChatDropHandler
{
    public IReadOnlyList<string> AcceptedKinds { get; } = [DragKinds.Files, DragKinds.FileContents];

    public bool CanHandle(IPageViewModel? pageVm) => pageVm is ConsoleViewModel || pageVm is not ITerminalInput;

    public string? BuildInsertText(IDragPayload payload, IPageViewModel? pageVm)
        => pageVm is ConsoleViewModel console ? console.FormatDroppedPaths(payload) : TerminalDropLogic.BuildInsertText(payload);
}
