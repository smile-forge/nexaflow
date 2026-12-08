using Nexaflow.Features.Common;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;

namespace Nexaflow.Session.FileSystems;

/// <summary>What a pane asks of the shell, answered by the runtime's <see cref="IShellServices"/>: its UI thread's delays, the
/// folders another part of the app is changing, its errors and the timing log.</summary>
public sealed class ShellFilePaneHost(IShellServices shell) : IFilePaneHost
{
    public IFilePaneDelay CreateDelay(TimeSpan after, Action elapsed) => new Delay(shell.CreateUiDelay(after, elapsed));

    public string? BusyMessageOf(string path) => shell.GetFolderBusyMessage(path);

    public event Action? BusyChanged
    {
        add    => shell.FolderBusyChanged += value;
        remove => shell.FolderBusyChanged -= value;
    }

    public void ShowError(string message) => shell.ShowError(message);

    public IDisposable? Measure(string name) => Timing.Measure(name);

    public void Note(string name, string value) => Timing.Note(name, value);

    /// <summary>The shell's UI delay, as the pane names one.</summary>
    private sealed class Delay(IUiTimer timer) : IFilePaneDelay
    {
        public bool IsRunning => timer.IsRunning;
        public void Restart() => timer.Restart();
        public void Stop() => timer.Stop();
        public void Dispose() => timer.Dispose();
    }
}
