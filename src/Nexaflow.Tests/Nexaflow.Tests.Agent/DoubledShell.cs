using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using NSubstitute;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The shell a page that acts on the machine is built on here. What the page queues and puts on the UI thread runs as the
/// session's own shell runs it; whatever would reach past the app — an elevated run, a question to the person, a page to open,
/// the clipboard — is recorded and answered by the test, and nothing else of the shell does anything.
/// </summary>
internal sealed class DoubledShell
{
    /// <summary>Every run the page asked to have elevated. No elevated bridge is ever started.</summary>
    public List<ElevatedRequest> Elevations { get; } = [];

    /// <summary>What an elevated run comes to: declined at the prompt, unless a test says otherwise.</summary>
    public Func<ElevatedRequest, ElevatedResult> Elevates { get; set; } = _ => ElevatedResult.Declined();

    public List<string> Errors { get; } = [];

    /// <summary>The questions put to the person, by their titles.</summary>
    public List<string> Questions { get; } = [];

    /// <summary>The person's answer to every question.</summary>
    public bool Confirms { get; set; } = true;

    /// <summary>What the person types into a prompt before pressing OK.</summary>
    public string Types { get; set; } = "";

    /// <summary>The folder the person picks when a page asks for one; none, as when the picker is dismissed, unless a test says.</summary>
    public string? PicksFolder { get; set; }

    /// <summary>The file the person picks when a page asks for one to open; none unless a test says.</summary>
    public string? PicksFile { get; set; }

    /// <summary>The file the person names when a page asks where to save; none unless a test says.</summary>
    public string? PicksSave { get; set; }

    public List<string> Opened { get; } = [];

    /// <summary>The parameters each tab of <see cref="Opened"/> was opened with.</summary>
    public List<Dictionary<string, string>?> OpenedWith { get; } = [];

    /// <summary>The shell the page is given, over <paramref name="session"/>'s for what stays inside the app.</summary>
    public IShellServices Over(IShellServices session)
    {
        var shell = Substitute.For<IShellServices>();

        shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>?>(), Arg.Any<CancellationToken>()))
             .Do(call => session.QueueBackgroundTask(call.ArgAt<IBackgroundTask>(0), call.ArgAt<Action<bool>?>(1), call.ArgAt<CancellationToken>(2)));
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => session.RunOnUiAsync(call.Arg<Action>()));
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => session.RunOnUiAsync(call.Arg<Func<Task<bool>>>()));
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => session.RunOnUiAsync(call.Arg<Func<Task<SearchOutcome>>>()));
        shell.RunOnUiAsync(Arg.Any<Func<Task<ToolResult>>>()).Returns(call => session.RunOnUiAsync(call.Arg<Func<Task<ToolResult>>>()));
        shell.CreateUiTimer(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>())
             .Returns(call => session.CreateUiTimer(call.ArgAt<TimeSpan>(0), call.ArgAt<Action>(1), call.ArgAt<UiTimerPriority>(2)));

        shell.RunElevatedAsync(Arg.Any<ElevatedRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var request = call.Arg<ElevatedRequest>();
            Elevations.Add(request);
            return Task.FromResult(Elevates(request));
        });

        shell.PickFolderAsync(Arg.Any<string?>(), Arg.Any<FileReach>()).Returns(_ => Task.FromResult(PicksFolder));
        shell.PickOpenFileAsync(Arg.Any<IReadOnlyList<string>?>(), Arg.Any<string?>(), Arg.Any<FileReach>()).Returns(_ => Task.FromResult(PicksFile));

        shell.PickSaveFileAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<FileReach>())
             .Returns(_ => Task.FromResult(PicksSave));

        shell.When(s => s.ShowError(Arg.Any<string>())).Do(call => Errors.Add(call.Arg<string>()));
        shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
             .Returns(call => Ask(call.ArgAt<string>(0)));
        shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
             .Returns(call => Ask(call.ArgAt<string>(0)));
        shell.When(s => s.ShowPrompt(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Action<string>>(), Arg.Any<Action>()))
             .Do(call =>
             {
                 Questions.Add(call.ArgAt<string>(0));
                 call.ArgAt<Action<string>>(3)(Types);
             });
        shell.When(s => s.OpenTab(Arg.Any<string>(), Arg.Any<Dictionary<string, string>?>(), Arg.Any<Page?>(), Arg.Any<bool>()))
             .Do(call =>
             {
                 Opened.Add(call.ArgAt<string>(0));
                 OpenedWith.Add(call.ArgAt<Dictionary<string, string>?>(1));
             });

        return shell;
    }

    private Task<bool> Ask(string title)
    {
        Questions.Add(title);
        return Task.FromResult(Confirms);
    }
}
