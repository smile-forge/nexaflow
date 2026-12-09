using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.IO.Terminal;

namespace Nexaflow.Features.Wsl.ChatHandlers;

/// <summary>
/// The AI bar's way into a WSL distro's shell. A <c>&gt;</c> sends the line there, always. A bare line is judged
/// (<see cref="WslShellViewModel.JudgeLine"/>): a command wins outright and no model sees it; a request scores nothing and is the
/// assistant's; an unclear one scores too low to win outright, which has the router ask the Disambiguation model, and it runs only if that
/// says it is a command. It serves only this feature's shell.
/// </summary>
public sealed class WslShellQueryHandler : IQueryHandler
{
    private const float Certain = 0.95f;

    /// <summary>Under the router's bar for a clear winner, so a model is asked.</summary>
    private const float Doubtful = 0.5f;

    public string Description =>
        "Runs the typed text, exactly as typed, as a command line in the active WSL distro's Linux shell. Choose it only if " +
        "that text is itself a valid shell command. Choose 0 if it is words asking for something to be done or explained, " +
        "even something a command could do: the assistant then does it.";

    public string? Symbol => ">";

    public float CanProcess(string input, bool prefixed, IPageViewModel? pageVm = null)
    {
        if (pageVm is not WslShellViewModel shell) return 0f;
        if (prefixed) return Certain;

        return shell.JudgeLine(input) switch
        {
            ConsoleLineVerdict.Command => Certain,
            ConsoleLineVerdict.Unclear => Doubtful,
            _                          => 0f,
        };
    }

    public Task<string?> ProcessAsync(string input, bool prefixed, IPageViewModel? pageVm = null)
    {
        if (pageVm is WslShellViewModel shell) shell.SendCommand(input);
        return Task.FromResult<string?>(null);   // silent — the output is the terminal itself
    }
}
