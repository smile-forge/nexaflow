using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem.Controls;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Features.WindowsFileSystem.Views;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Session.FileSystems;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>A shell delay on the UI dispatcher: stopped, then told, as the shell's own are.</summary>
internal sealed class DispatcherDelay : IUiTimer
{
    private readonly DispatcherTimer _timer;

    public DispatcherDelay(TimeSpan interval, Action elapsed)
    {
        _timer = new DispatcherTimer { Interval = interval };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            elapsed();
        };
    }

    public TimeSpan Interval { get => _timer.Interval; set => _timer.Interval = value; }
    public bool IsRunning => _timer.IsEnabled;
    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();
    public void Restart() { _timer.Stop(); _timer.Start(); }
    public void Dispose() => _timer.Stop();
}
